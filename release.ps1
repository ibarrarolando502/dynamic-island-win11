<#
Собирает выпуск: установщик, подписанное описание для автоматического обновления и архив. Всё ложится в свою папку, dist\v1.0.1.
    powershell -ExecutionPolicy Bypass -File release.ps1 -Version 1.0.1 -News "Что нового, одной-двумя фразами"
Чтобы выложить его на GitHub, добавьте -Publish; для этого нужна программа gh и вход в неё (gh auth login).
Если выкладывали руками на сайте, проверьте, увидят ли его острова: release.ps1 -Check. Эта команда ничего не собирает.

Подпись — то, почему остров верит обновлению. Закрытый ключ создаётся при первом запуске и лежит вне проекта, в %APPDATA%\DynamicIsland-release\signing.key.
Сохраните его копию и никому не отдавайте: без него уже поставленные острова новых версий не примут.
#>
param(
    [string]$Version = '',
    [string]$News = '',
    [string]$Repository = '',
    [string]$Output = '',
    [string]$KeyFile = (Join-Path $env:APPDATA 'DynamicIsland-release\signing.key'),
    [switch]$Publish,
    [switch]$Check
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # с полосой хода PowerShell качает в разы медленнее
$utf8 = New-Object Text.UTF8Encoding $false
$project = Join-Path $PSScriptRoot 'src\Island\Island.csproj'
$updates = Join-Path $PSScriptRoot 'src\Island\Setup\Updates.cs'

function Edit-File([string]$Path, [string]$Pattern, [string]$Text) {
    $old = [IO.File]::ReadAllText($Path)
    $new = [regex]::Replace($old, $Pattern, { param($m) $m.Groups[1].Value + $Text + $m.Groups[2].Value })
    if ($new -ne $old) { [IO.File]::WriteAllText($Path, $new, $utf8) }
}

# Репозиторий, из которого остров обновляется. Достаточно назвать его один раз. Ошибка здесь навсегда оставила бы поставленные острова без обновлений.
if ($Repository) {
    $Repository = $Repository.Trim() -replace '^(https?://)?(www\.)?github\.com/', '' -replace '/+$', '' -replace '\.git$', ''
    if ($Repository -notmatch '^[\w.-]+/[\w.-]+$') { throw "Репозиторий нужен в виде владелец/название, а не «$Repository»." }
    try { Invoke-WebRequest "https://github.com/$Repository" -Method Head -UseBasicParsing | Out-Null }
    catch { throw "Репозитория https://github.com/$Repository не видно. Проверьте название и то, что он открытый: из закрытого остров обновиться не сможет." }
    Edit-File $updates '(Repository = ")[^"]*(")' $Repository
}
$Repository = [regex]::Match([IO.File]::ReadAllText($updates), 'Repository = "([^"]*)"').Groups[1].Value
$releases = "https://github.com/$Repository/releases"

# Версия
if ($Version) {
    if ($Version -notmatch '^\d+\.\d+(\.\d+)?$') { throw "Версия нужна в виде 1.0 или 1.0.1, а не «$Version»." }
    Edit-File $project '(<Version>)[^<]*(</Version>)' $Version
}
$Version = [regex]::Match([IO.File]::ReadAllText($project), '<Version>([^<]*)</Version>').Groups[1].Value
$parts = [Version]$Version
$name = "$($parts.Major).$($parts.Minor)" + $(if ($parts.Build -gt 0) { ".$($parts.Build)" })
if (-not $Output) { $Output = Join-Path $PSScriptRoot "dist\v$name" }
$setup = Join-Path $Output 'DynamicIslandSetup.exe'
$note = Join-Path $Output 'update.txt'

# Скачивает выпуск так же, как поставленные острова, без входа в GitHub, и сверяет с тем, что собрано здесь.
function Test-Release {
    $folder = Join-Path ([IO.Path]::GetTempPath()) "island-check-$PID"
    New-Item -ItemType Directory $folder | Out-Null
    try {
        foreach ($pair in @($note, "$releases/latest/download/update.txt"), @($setup, "$releases/download/v$name/DynamicIslandSetup.exe")) {
            $file = Split-Path $pair[0] -Leaf; $copy = Join-Path $folder $file
            try { Invoke-WebRequest $pair[1] -OutFile $copy -UseBasicParsing }
            catch { throw "Острова не найдут $file по адресу $($pair[1]). Проверьте, что файл приложен, метка написана как v$name, а выпуск не черновик и не предварительный." }
            if ((Get-FileHash $copy).Hash -ne (Get-FileHash $pair[0]).Hash) { throw "$file на GitHub не тот, что в $Output. Приложите к выпуску оба файла из одной сборки." }
        }
        Write-Host "Выпуск $name на месте, острова его увидят."
    } finally { Remove-Item $folder -Recurse -Force -Confirm:$false }
}
if ($Check) {
    Test-Release
    return
}

# То, что помешало бы выложить, лучше узнать до сборки.
if ($Publish) {
    if (-not $Repository) { throw 'Неизвестно, куда выкладывать: добавьте -Repository владелец/название.' }
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'Нет программы gh. Поставьте её: winget install GitHub.cli, потом войдите: gh auth login.' }
    gh api "repos/$Repository/commits?per_page=1" --silent
    if ($LASTEXITCODE -ne 0) { throw 'Репозиторий пуст или вы не вошли в gh. Выпуску нужен хотя бы один файл в репозитории, например README, и вход: gh auth login.' }
    try { $latest = $utf8.GetString((New-Object Net.WebClient).DownloadData("$releases/latest/download/update.txt")) } catch { $latest = '' } # выпусков ещё нет
    if ($latest -match '^version (\S+)' -and [Version]$Matches[1] -ge [Version]$name) { throw "На GitHub уже $($Matches[1]). Острова ставят только более новую: номер нужно увеличить, даже если тот выпуск удалён." }
}

# Ключ
$known = [regex]::Match([IO.File]::ReadAllText($updates), 'PublicKey = "([^"]*)"').Groups[1].Value
if (-not (Test-Path $KeyFile)) {
    if ($known) { throw "Нет закрытого ключа $KeyFile, а острова уже ждут подписи именно им." }
    $options = New-Object Security.Cryptography.CngKeyCreationParameters
    $options.ExportPolicy = [Security.Cryptography.CngExportPolicies]::AllowPlaintextExport
    $fresh = [Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::ECDsaP256, [NullString]::Value, $options) # с $null вышла бы пустая строка, и ключ осел бы в хранилище Windows
    New-Item -ItemType Directory -Force (Split-Path $KeyFile) | Out-Null
    [IO.File]::WriteAllText($KeyFile, [Convert]::ToBase64String($fresh.Export([Security.Cryptography.CngKeyBlobFormat]::EccPrivateBlob)))
    Write-Host "Создан ключ для подписи: $KeyFile. Сохраните его копию."
}
$key = [Security.Cryptography.CngKey]::Import([Convert]::FromBase64String([IO.File]::ReadAllText($KeyFile)), [Security.Cryptography.CngKeyBlobFormat]::EccPrivateBlob)
$point = $key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob) | Select-Object -Skip 8
[byte[]]$prefix = 0x30,0x59,0x30,0x13,0x06,0x07,0x2A,0x86,0x48,0xCE,0x3D,0x02,0x01,0x06,0x08,0x2A,0x86,0x48,0xCE,0x3D,0x03,0x01,0x07,0x03,0x42,0x00,0x04
$public = [Convert]::ToBase64String([byte[]]($prefix + $point))
if ($known -and $known -ne $public) { throw 'Этот ключ не от прежних выпусков: поставленные острова новой версии не поверят.' }
if (-not $known) { Edit-File $updates '(PublicKey = ")[^"]*(")' $public }

# Ищет в программе путь к папке того, кто её собирал: и открыто, и внутри сжатых сведений для отладки. Опубликованное назад не вернуть.
function Test-Personal([string]$Path) {
    $latin = [Text.Encoding]::GetEncoding(28591)
    $bytes = [IO.File]::ReadAllBytes($Path)
    $text = $latin.GetString($bytes)
    $texts = New-Object Collections.Generic.List[string]
    $texts.Add($text)
    for ($at = $text.IndexOf('MPDB', [StringComparison]::Ordinal); $at -ge 0; $at = $text.IndexOf('MPDB', $at + 4, [StringComparison]::Ordinal)) {
        $packed = New-Object IO.MemoryStream -ArgumentList $bytes, ($at + 8), ($bytes.Length - $at - 8)
        $plain = New-Object IO.MemoryStream
        try { (New-Object IO.Compression.DeflateStream -ArgumentList $packed, ([IO.Compression.CompressionMode]::Decompress)).CopyTo($plain) } catch { } # эти четыре буквы встречаются и просто так
        $texts.Add($latin.GetString($plain.ToArray()))
    }
    $user = [regex]::Escape($env:USERNAME)
    $wide = (($env:USERNAME.ToCharArray() | ForEach-Object { [regex]::Escape($_) }) -join '\x00')
    foreach ($item in $texts) { if ($item -match "Users[^a-z]{1,2}$user" -or $item -match "U\x00s\x00e\x00r\x00s\x00.\x00$wide") { return $true } }
    return $false
}

# Сборка: в копии, чтобы не оставлять в проекте папок bin и obj
$work = Join-Path ([IO.Path]::GetTempPath()) "island-release-$PID"
robocopy $PSScriptRoot $work /E /XD bin obj dist concept .git /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw 'Не вышло скопировать исходники.' }
try {
    dotnet publish (Join-Path $work 'src\Island') -c Release -o (Join-Path $work 'out') -v q --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Сборка не удалась.' }
    if (Test-Personal (Join-Path $work 'out\DynamicIsland.exe')) { throw 'В программе остался путь к вашей папке пользователя. Проверьте PathMap в Directory.Build.props.' }
    New-Item -ItemType Directory -Force $Output | Out-Null
    Copy-Item (Join-Path $work 'out\DynamicIsland.exe') $setup -Force

    # Внутри программы лежит среда .NET, а её условия требуют передавать их вместе с ней.
    $runtime = [regex]::Match([IO.File]::ReadAllText((Join-Path $work 'src\Island\obj\project.assets.json')), '"Microsoft\.NETCore\.App\.Runtime\.win-x64",\s*"version": "\[([^,\]]+)').Groups[1].Value
    $packages = ((dotnet nuget locals global-packages --list) -replace '^[^:]*:\s*', '')
    $terms = "Остров собран вместе со средой .NET $runtime. Ниже условия, на которых она распространяется, и уведомления о её частях.`r`nПодробнее: https://github.com/dotnet/core/blob/main/license-information-windows.md`r`n"
    foreach ($file in 'LICENSE.TXT', 'THIRD-PARTY-NOTICES.TXT') { $terms += "`r`n`r`n" + [IO.File]::ReadAllText((Join-Path $packages "microsoft.netcore.app.runtime.win-x64\$runtime\$file")) }
    $licenses = Join-Path $work 'Лицензии.txt'
    [IO.File]::WriteAllText($licenses, $terms, (New-Object Text.UTF8Encoding $true))

    # Описание для обновления
    $signed = "version $name`nsha256 $((Get-FileHash $setup -Algorithm SHA256).Hash)`n" + $(if ($News) { ($News -replace "`r", '') + "`n" })
    $signer = New-Object Security.Cryptography.ECDsaCng $key
    $signer.HashAlgorithm = [Security.Cryptography.CngAlgorithm]::Sha256
    $signature = [Convert]::ToBase64String($signer.SignData($utf8.GetBytes($signed)))
    [IO.File]::WriteAllText($note, "${signed}signature $signature`n", $utf8)

    # Архив
    $zip = Join-Path $Output "DynamicIsland-$name.zip"
    Remove-Item $zip -ErrorAction SilentlyContinue
    Compress-Archive -Path $setup, (Join-Path $PSScriptRoot 'packaging\Прочти меня.txt'), $licenses -DestinationPath $zip -CompressionLevel Optimal
} finally { Remove-Item $work -Recurse -Force -Confirm:$false -ErrorAction SilentlyContinue }

Get-Item $setup, $note, $zip | Select-Object Name, Length | Format-Table -AutoSize | Out-String | Write-Host
Write-Host "Готово: $Output"
Write-Host "Метка выпуска на GitHub: v$name. Приложить нужно DynamicIslandSetup.exe и update.txt, архив — по желанию."

if ($Publish) {
    $about = [IO.Path]::GetTempFileName() # через файл: кавычки в параметрах PowerShell теряет
    [IO.File]::WriteAllText($about, $(if ($News) { $News } else { "Версия $name" }), $utf8)
    gh release create "v$name" $setup $note $zip --repo $Repository --title "Остров $name" --notes-file $about --latest
    $isPublished = $LASTEXITCODE -eq 0
    Remove-Item $about
    if (-not $isPublished) { throw 'GitHub выпуск не принял.' }
    Test-Release
}
