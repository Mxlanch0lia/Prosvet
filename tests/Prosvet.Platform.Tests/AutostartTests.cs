using System.Xml.Linq;
using Prosvet.Platform;

namespace Prosvet.Platform.Tests;

public sealed class AutostartTests
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    [Fact]
    public void Build_CreatesExpectedTaskXml()
    {
        const string sid = "S-1-5-21-123456789-1001";
        const string command = @"C:\ProgramData\Prosvet\app\Prosvet.exe";

        var xml = AutostartXml.Build(sid, command);
        var document = XDocument.Parse(xml);

        Assert.Equal("1.3", document.Root!.Attribute("version")?.Value);
        var logon = document.Descendants(Ns + "LogonTrigger").Single();
        Assert.Equal(sid, logon.Element(Ns + "UserId")?.Value);
        Assert.Equal("true", logon.Element(Ns + "Enabled")?.Value);

        var principal = document.Descendants(Ns + "Principal").Single();
        Assert.Equal("Author", principal.Attribute("id")?.Value);
        Assert.Equal(sid, principal.Element(Ns + "UserId")?.Value);
        Assert.Equal("InteractiveToken", principal.Element(Ns + "LogonType")?.Value);
        Assert.Equal("HighestAvailable", principal.Element(Ns + "RunLevel")?.Value);

        var settings = document.Descendants(Ns + "Settings").Single();
        Assert.Equal("IgnoreNew", settings.Element(Ns + "MultipleInstancesPolicy")?.Value);
        Assert.Equal("false", settings.Element(Ns + "DisallowStartIfOnBatteries")?.Value);
        Assert.Equal("false", settings.Element(Ns + "StopIfGoingOnBatteries")?.Value);
        Assert.Equal("PT0S", settings.Element(Ns + "ExecutionTimeLimit")?.Value);

        var actions = document.Descendants(Ns + "Actions").Single();
        Assert.Equal("Author", actions.Attribute("Context")?.Value);
        var exec = actions.Element(Ns + "Exec")!;
        Assert.Equal(command, exec.Element(Ns + "Command")?.Value);
        Assert.Equal("--tray", exec.Element(Ns + "Arguments")?.Value);
    }

    [Fact]
    public void Build_EscapesXmlSpecialCharacters()
    {
        const string command = @"C:\Program Files\A&B\Prosvet.exe";
        var xml = AutostartXml.Build("S-1-5-18", command);
        var document = XDocument.Parse(xml);
        Assert.Equal(command, document.Descendants(Ns + "Command").Single().Value);
    }

    [Fact]
    public void WriteFile_WritesUtf16WithBom()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Root, "task.xml");
        var xml = AutostartXml.Build("S-1-5-18", @"C:\Prosvet\Prosvet.exe");

        AutostartXml.WriteFile(path, xml);

        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length > 2);
        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xFE, bytes[1]);
        var text = File.ReadAllText(path);
        Assert.Contains("encoding=\"UTF-16\"", text);
        Assert.Equal(@"C:\Prosvet\Prosvet.exe", XDocument.Parse(text).Descendants(Ns + "Command").Single().Value);
    }
}
