using System.Diagnostics;
using System.Runtime.InteropServices;
using Xunit;

namespace FutureCop.Gpu.Tests;

/// <summary>Marks tests requiring the Linux x64 ELF audit interface.</summary>
public sealed class LinuxX64FactAttribute : FactAttribute
{
    /// <summary>Reports unsupported platforms as skipped rather than a successful test.</summary>
    public LinuxX64FactAttribute()
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            Skip = "The framebuffer fault injection requires Linux x64 ELF auditing.";
    }
}

/// <summary>Exercises the real probe with an ELF audit module that makes its offscreen FBO incomplete.</summary>
public sealed class PresentProbeTests
{
    [LinuxX64Fact]
    public async Task PresentProbeRejectsDirectFallbackEvenWhenImagesMatch()
    {
        string scratch = Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(),
            "fc-present-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            string source = Path.Combine(scratch, "audit.c");
            string audit = Path.Combine(scratch, "audit.so");
            await File.WriteAllTextAsync(source, @"
#define _GNU_SOURCE
#include <link.h>
#include <string.h>
static unsigned int unavailable(unsigned int target) { (void)target; return 0x8CDD; }
unsigned int la_version(unsigned int v) { (void)v; return LAV_CURRENT; }
unsigned int la_objopen(struct link_map *m, Lmid_t l, uintptr_t *c) { (void)m; (void)l; (void)c; return LA_FLG_BINDTO | LA_FLG_BINDFROM; }
uintptr_t la_symbind64(Elf64_Sym *s, unsigned int i, uintptr_t *r, uintptr_t *d, unsigned int *f, const char *n) { (void)i; (void)r; (void)d; (void)f; return strcmp(n, ""glCheckFramebufferStatus"") == 0 ? (uintptr_t)&unavailable : s->st_value; }");
            var compile = new ProcessStartInfo("cc") { RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string arg in new[] { "-shared", "-fPIC", source, "-o", audit }) compile.ArgumentList.Add(arg);
            var compiled = await Run(compile);
            Assert.True(compiled.ExitCode == 0, compiled.Output);

            string probe = Path.Combine(AppContext.BaseDirectory, "FcGpuProbe.dll");
            var run = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            { RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string arg in new[] { probe, "present", "--software", "--out", scratch })
                run.ArgumentList.Add(arg);
            run.Environment["LD_AUDIT"] = audit;
            run.Environment["LIBGL_ALWAYS_SOFTWARE"] = "1";
            run.Environment["MESA_LOADER_DRIVER_OVERRIDE"] = "llvmpipe";
            run.Environment["GALLIUM_DRIVER"] = "llvmpipe";
            var result = await Run(run);
            Assert.Equal(1, result.ExitCode);
            Assert.Contains("offscreen", result.Output, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("0x8CDD", result.Output);
            Assert.DoesNotContain("present: identical -> OK", result.Output);
        }
        finally { Directory.Delete(scratch, recursive: true); }
    }

    private static async Task<(int ExitCode, string Output)> Run(ProcessStartInfo start)
    {
        using var child = Process.Start(start)!;
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        var exit = child.WaitForExitAsync();
        try
        {
            await Task.WhenAll(exit, stdout, stderr).WaitAsync(TimeSpan.FromSeconds(20));
            return (child.ExitCode, await stdout + await stderr);
        }
        catch (TimeoutException)
        {
            if (!child.HasExited)
            {
                try { child.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (child.HasExited) { }
                await exit.WaitAsync(TimeSpan.FromSeconds(3));
            }
            throw new TimeoutException($"{start.FileName} timed out waiting for exit or output");
        }
    }
}
