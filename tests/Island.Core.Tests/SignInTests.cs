using System.Xml.Linq;
using Island.Core.Dock;

namespace Island.Core.Tests;

public class SignInTests
{
    const string User = "S-1-5-21-1-2-3-1001", File = @"C:\Users\Том & <Джерри>\Programs\Island.exe";
    static readonly XNamespace s_task = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    static XElement Parse(string text) => XDocument.Parse(text).Root!;
    static string Value(XElement task, params string[] path) => path.Aggregate(task, (its, name) => its.Element(s_task + name)!).Value;

    [Fact]
    public void TaskStartsTheProgramForItsOwnUserWithOrdinaryRights()
    {
        var task = Parse(SignInTask.Write(File, "--sign-in", User, "Панель & остров"));
        Assert.Equal(File, Value(task, "Actions", "Exec", "Command"));
        Assert.Equal("--sign-in", Value(task, "Actions", "Exec", "Arguments"));
        Assert.Equal(@"C:\Users\Том & <Джерри>\Programs", Value(task, "Actions", "Exec", "WorkingDirectory"));
        Assert.Equal("Панель & остров", Value(task, "RegistrationInfo", "Description"));
        Assert.Equal(User, Value(task, "Triggers", "LogonTrigger", "UserId")); // «любому пользователю» обычному человеку завести нельзя
        Assert.Equal(User, Value(task, "Principals", "Principal", "UserId"));
        Assert.Equal("LeastPrivilege", Value(task, "Principals", "Principal", "RunLevel"));
        Assert.Equal("InteractiveToken", Value(task, "Principals", "Principal", "LogonType"));
    }

    [Fact]
    public void TaskDoesNotWaitForTheChargerAndRunsAtFullStrength()
    {
        var settings = Parse(SignInTask.Write(File, "", User, "")).Element(s_task + "Settings")!;
        Assert.Equal("false", Value(settings, "DisallowStartIfOnBatteries"));
        Assert.Equal("false", Value(settings, "StopIfGoingOnBatteries"));
        Assert.Equal("4", Value(settings, "Priority")); // 7, как по умолчанию, — это низкий приоритет и у диска
        Assert.Null(settings.Element(s_task + "Delay"));
    }

    /// <summary>В схеме Windows порядок частей задан, и написанное в другом планировщик не примет.</summary>
    [Fact]
    public void PartsStandInTheOrderOfTheSchema()
    {
        var task = Parse(SignInTask.Write(File, "--sign-in", User, "О себе"));
        Assert.Equal(["RegistrationInfo", "Triggers", "Principals", "Settings", "Actions"], task.Elements().Select(its => its.Name.LocalName));
        Assert.Equal(["Command", "Arguments", "WorkingDirectory"], task.Descendants(s_task + "Exec").Elements().Select(its => its.Name.LocalName));
    }

    [Fact]
    public void EachUserHasTheirOwnTask() => Assert.NotEqual(SignInTask.Name("DynamicIsland", User), SignInTask.Name("DynamicIsland", User + "0"));

    [Fact]
    public void TaskIsRecognized()
    {
        string its = SignInTask.Write(File, "--sign-in", User, "О себе");
        Assert.True(SignInTask.IsSame(its, File, "--sign-in"));
        Assert.True(SignInTask.IsSame(its, File.ToUpperInvariant(), "--sign-in"));
        Assert.False(SignInTask.IsSame(its, @"C:\Island.exe", "--sign-in")); // программу переставили
        Assert.False(SignInTask.IsSame(its, File, "--other"));
        Assert.False(SignInTask.IsSame(its.Replace("<Version>1</Version>", ""), File, "--sign-in")); // записано не этим островом
        Assert.False(SignInTask.IsSame("", File, "--sign-in"));
    }

    [Fact]
    public void DisabledTaskStaysDisabled()
    {
        Assert.True(SignInTask.IsEnabled(SignInTask.Write(File, "", User, "")));
        Assert.False(SignInTask.IsEnabled(SignInTask.Write(File, "", User, "", isEnabled: false)));
        // Планировщик опускает то, что совпало с его умолчанием, а у повода есть и свой такой же признак.
        Assert.True(SignInTask.IsEnabled("<Task><Settings><Priority>4</Priority></Settings></Task>"));
        Assert.True(SignInTask.IsEnabled("<Task><Triggers><LogonTrigger><Enabled>false</Enabled></LogonTrigger></Triggers><Settings><Priority>4</Priority></Settings></Task>"));
        Assert.False(SignInTask.IsEnabled("<Task><Triggers><LogonTrigger><Enabled>true</Enabled></LogonTrigger></Triggers><Settings><Enabled>false</Enabled></Settings></Task>"));
    }

    [Theory]
    [InlineData(@"""C:\A b\I.exe""", @"C:\A b\I.exe")]
    [InlineData(@"""C:\A b\I.exe"" --startup", @"C:\A b\I.exe")]
    [InlineData(@"  ""C:\A b\I.exe""  ", @"C:\A b\I.exe")]
    [InlineData(@"C:\A b\I.exe", @"C:\A b\I.exe")]
    [InlineData(@"""C:\A b\I.exe", @"C:\A b\I.exe")] // кавычку потеряли
    [InlineData("", "")]
    public void ProgramIsFoundInTheStartupLine(string command, string file) => Assert.Equal(file, SignInTask.ProgramOf(command));

    [Fact]
    public void OneFallIsForgiven()
    {
        var falls = new ExplorerFalls();
        Assert.False(falls.Add(0xC0000409, 100));
        Assert.False(falls.Add(0xC0000409, 100 + ExplorerFalls.Near + 1)); // это уже не подряд
        Assert.True(falls.Add(0xC0000005, 100 + ExplorerFalls.Near + 30));
    }

    [Fact]
    public void AfterRetreatTheCountStartsAnew()
    {
        var falls = new ExplorerFalls();
        falls.Add(0xC0000005, 0);
        Assert.True(falls.Add(0xC0000005, 30));
        Assert.False(falls.Add(0xC0000005, 40)); // панель успели включить снова, и это падение у неё первое
        Assert.True(falls.Add(0xC0000005, 50));
    }

    /// <summary>Проводник перезапускают и сами: из диспетчера задач, установщики, обновления.</summary>
    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(0x40010004u)]
    [InlineData(0xFFFFFFFFu)]
    public void RestartIsNotAFall(uint code)
    {
        var falls = new ExplorerFalls();
        for (int i = 0; i < 5; i++) Assert.False(falls.Add(code, i));
        Assert.False(falls.Add(0xC0000005, 5));
        Assert.True(falls.Add(0xC0000005, 6));
    }
}
