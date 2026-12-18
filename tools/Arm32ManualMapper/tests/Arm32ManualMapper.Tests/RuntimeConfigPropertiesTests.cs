using System.IO;
using Xunit;

namespace Arm32ManualMapper.Tests;

/// <summary>
/// The manual host must hand the app's runtimeconfig.json configProperties to coreclr_initialize
/// like dotnet's own host, or settings such as System.Runtime.TieredCompilation are dropped.
/// </summary>
public class RuntimeConfigPropertiesTests
{
    private static string WriteApp(string? runtimeConfig)
    {
        string dir = Directory.CreateTempSubdirectory("fc-mapper-rc").FullName;
        string dll = Path.Combine(dir, "App.dll");
        File.WriteAllBytes(dll, Array.Empty<byte>());
        if (runtimeConfig is not null) File.WriteAllText(Path.Combine(dir, "App.runtimeconfig.json"), runtimeConfig);
        return dll;
    }

    [Fact]
    public void ConfigPropertiesBecomeRuntimePropertiesWithDotnetHostSpelling()
    {
        string dll = WriteApp("""
            {
              "runtimeOptions": {
                "tfm": "net10.0",
                "framework": { "name": "Microsoft.NETCore.App", "version": "10.0.0" },
                "configProperties": {
                  "System.Runtime.TieredCompilation": false,
                  "System.GC.Concurrent": true,
                  "Custom.Text": "abc",
                  "Custom.Number": 3
                }
              }
            }
            """);

        var properties = Program.ReadRuntimeConfigProperties(dll);

        Assert.Equal(new[]
        {
            ("System.Runtime.TieredCompilation", "false"),
            ("System.GC.Concurrent", "true"),
            ("Custom.Text", "abc"),
            ("Custom.Number", "3"),
        }, properties.ToArray());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{ \"runtimeOptions\": { \"tfm\": \"net10.0\" } }")]
    [InlineData("not json")]
    public void MissingOrUnreadableRuntimeConfigYieldsNoProperties(string? runtimeConfig)
    {
        Assert.Empty(Program.ReadRuntimeConfigProperties(WriteApp(runtimeConfig)));
    }
}
