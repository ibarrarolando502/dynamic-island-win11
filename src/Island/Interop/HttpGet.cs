using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Networking.WinHttp;

namespace Island.Interop;

/// <summary>
/// Запрос GET через WinHTTP: в памяти он обходится почти вдвое дешевле, чем HttpClient. Прокси, сжатие и переадресация — забота системы,
/// и с https на http она по умолчанию не переходит. Методы ждут ответа, поэтому вызывать их можно только в фоне.
/// </summary>
sealed unsafe class HttpGet : IDisposable
{
    /// <summary>Сообщения о том, что начатый шаг закончен.</summary>
    const uint Reports = PInvoke.WINHTTP_CALLBACK_STATUS_SENDREQUEST_COMPLETE | PInvoke.WINHTTP_CALLBACK_STATUS_HEADERS_AVAILABLE | PInvoke.WINHTTP_CALLBACK_STATUS_READ_COMPLETE
        | PInvoke.WINHTTP_CALLBACK_STATUS_REQUEST_ERROR | PInvoke.WINHTTP_CALLBACK_STATUS_HANDLE_CLOSING;

    readonly long _deadline, _maxSize;
    readonly void* _session, _connection, _request;
    GCHandle _self; // не readonly: иначе Free освободил бы копию
    long _size;

    // WinHTTP работает асинхронно, иначе зависший запрос было бы нечем прервать. Чем кончился шаг, она сообщает в своём потоке.
    readonly AutoResetEvent _reported = new(false);
    volatile bool _isFailed, _isClosed;
    volatile uint _count;

    /// <param name="headers">Дополнительные заголовки, каждый заканчивается переводом строки.</param>
    /// <param name="maxSize">Байты после распаковки.</param>
    /// <param name="timeout">Миллисекунды на весь ответ, как бы ни тянул сервер.</param>
    public HttpGet(Uri link, string headers, long maxSize = 32 << 20, int timeout = 120_000)
    {
        (_deadline, _maxSize) = (Environment.TickCount64 + timeout, maxSize);
        _self = GCHandle.Alloc(this);
        fixed (char* agent = Program.Name, host = link.IdnHost, path = link.PathAndQuery, lines = headers)
        {
            _session = PInvoke.WinHttpOpen(agent, WINHTTP_ACCESS_TYPE.WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, default, default, PInvoke.WINHTTP_FLAG_ASYNC);
            uint compression = PInvoke.WINHTTP_DECOMPRESSION_FLAG_GZIP | PInvoke.WINHTTP_DECOMPRESSION_FLAG_DEFLATE;
            PInvoke.WinHttpSetOption(_session, PInvoke.WINHTTP_OPTION_DECOMPRESSION, &compression, sizeof(uint));
            _connection = PInvoke.WinHttpConnect(_session, host, (ushort)link.Port, 0);
            var flags = link.Scheme == Uri.UriSchemeHttps ? WINHTTP_OPEN_REQUEST_FLAGS.WINHTTP_FLAG_SECURE : 0;
            _request = PInvoke.WinHttpOpenRequest(_connection, default, path, default, default, null, flags);
            nint self = GCHandle.ToIntPtr(_self);
            PInvoke.WinHttpSetOption(_request, PInvoke.WINHTTP_OPTION_CONTEXT_VALUE, &self, (uint)sizeof(nint));
            PInvoke.WinHttpSetStatusCallback(_request, &OnReport, Reports, 0);

            if (!Finish(PInvoke.WinHttpSendRequest(_request, lines, (uint)headers.Length, null, 0, 0, (nuint)self))) return;
        }
        uint status, size = sizeof(uint);
        if (Finish(PInvoke.WinHttpReceiveResponse(_request, null))
            && PInvoke.WinHttpQueryHeaders(_request, PInvoke.WINHTTP_QUERY_STATUS_CODE | PInvoke.WINHTTP_QUERY_FLAG_NUMBER, default, &status, &size, null)) Status = (int)status;
    }

    /// <summary>Код ответа; ноль, если ответа нет.</summary>
    public int Status { get; }

    /// <param name="name">Одна из констант WINHTTP_QUERY.</param>
    /// <returns>null, если такого заголовка в ответе нет.</returns>
    public string? Header(uint name)
    {
        const int length = 256;
        var text = stackalloc char[length];
        uint size = length * sizeof(char);
        return PInvoke.WinHttpQueryHeaders(_request, name, default, text, &size, null) ? new string(text) : null;
    }

    /// <summary>Читает следующую часть ответа.</summary>
    /// <returns>Сколько байтов прочитано; ноль — ответ кончился.</returns>
    /// <exception cref="IOException">Связь прервалась или время вышло.</exception>
    /// <exception cref="InvalidDataException">Ответ слишком большой.</exception>
    public int Read(byte[] buffer)
    {
        fixed (byte* bytes = buffer)
        {
            if (!Finish(PInvoke.WinHttpReadData(_request, bytes, (uint)buffer.Length, null)))
            {
                Dispose(); // до этого WinHTTP ещё может писать в буфер
                throw new IOException();
            }
        }
        _size += _count;
        if (_size > _maxSize) throw new InvalidDataException();
        return (int)_count;
    }

    /// <summary>Ждёт, пока WinHTTP закончит начатый шаг, но не дольше общего срока.</summary>
    bool Finish(bool isStarted) => isStarted && _reported.WaitOne((int)Math.Max(0, _deadline - Environment.TickCount64)) && !_isFailed;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnReport(void* handle, nuint context, uint report, void* information, uint length)
    {
        var self = (HttpGet)GCHandle.FromIntPtr((nint)context).Target!;
        switch (report)
        {
            case PInvoke.WINHTTP_CALLBACK_STATUS_READ_COMPLETE: self._count = length; break;
            case PInvoke.WINHTTP_CALLBACK_STATUS_REQUEST_ERROR: self._isFailed = true; break;
            case PInvoke.WINHTTP_CALLBACK_STATUS_HANDLE_CLOSING: self._isClosed = true; break;
        }
        self._reported.Set();
    }

    public void Dispose()
    {
        if (!_self.IsAllocated) return;
        // Закрытие прерывает начатое, но пока о нём не сообщили, WinHTTP ещё пользуется и буфером, и этим объектом.
        if (_request != null && PInvoke.WinHttpCloseHandle(_request))
            while (!_isClosed) _reported.WaitOne();
        PInvoke.WinHttpCloseHandle(_connection);
        PInvoke.WinHttpCloseHandle(_session);
        _self.Free(); // событие освободит сборщик мусора: поток WinHTTP, сообщив о закрытии, мог ещё не выйти из Set
    }
}
