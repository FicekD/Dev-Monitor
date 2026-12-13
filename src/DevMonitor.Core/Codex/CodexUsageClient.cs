using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace DevMonitor.Core.Codex;

public sealed class CodexUsageClient
{
    public async Task<CodexUsage> FetchAsync(CancellationToken cancellationToken)
    {
        var (file, script) = FindCommand() ?? throw new InvalidOperationException(
            "The Codex executable was not found. Install Codex and sign in with ChatGPT.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        using var server = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = file,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8,
            },
        };
        if (script is not null)
            server.StartInfo.ArgumentList.Add(script);
        server.StartInfo.ArgumentList.Add("app-server");
        try
        {
            server.Start();
        }
        catch (Win32Exception error)
        {
            throw new InvalidOperationException("The Codex App Server could not start.", error);
        }

        var drain = server.StandardError.BaseStream.CopyToAsync(Stream.Null);
        try
        {
            var input = server.StandardInput;
            await input.WriteLineAsync("""
                {"id":1,"method":"initialize","params":{"clientInfo":{"name":"dev_monitor","title":"Dev Monitor","version":"1"}}}
                """.AsMemory(), token);
            await input.FlushAsync(token);
            await ReadResultAsync(server.StandardOutput, 1, token);
            await input.WriteLineAsync("""{"method":"initialized"}""".AsMemory(), token);
            await input.WriteLineAsync("""{"id":2,"method":"account/rateLimits/read"}""".AsMemory(), token);
            await input.FlushAsync(token);
            var result = await ReadResultAsync(server.StandardOutput, 2, token);
            return CodexUsage.Parse(result, DateTimeOffset.UtcNow);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Codex did not report usage limits within 20 seconds.");
        }
        finally
        {
            server.StandardInput.Close();
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            try
            {
                await server.WaitForExitAsync(shutdown.Token);
            }
            catch (OperationCanceledException)
            {
                try { server.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (server.HasExited) { }
            }
            await drain.WaitAsync(shutdown.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    static async Task<JsonElement> ReadResultAsync(StreamReader output, int id, CancellationToken token)
    {
        while (await output.ReadLineAsync(token) is { } line)
        {
            using var document = JsonDocument.Parse(line);
            var message = document.RootElement;
            if (message.ValueKind != JsonValueKind.Object ||
                !message.TryGetProperty("id", out var responseId) ||
                responseId.ValueKind != JsonValueKind.Number || !responseId.TryGetInt32(out var response) || response != id ||
                message.TryGetProperty("method", out _))
                continue;

            if (message.TryGetProperty("result", out var result))
                return result.Clone();
            throw new InvalidOperationException(id == 1
                ? "The Codex App Server could not initialize. Update Codex and try again."
                : "Codex could not read usage limits. Check that Codex is signed in with ChatGPT.");
        }
        throw new InvalidOperationException("The Codex App Server exited before it reported usage limits.");
    }

    static (string File, string? Script)? FindCommand()
    {
        var windows = OperatingSystem.IsWindows();
        var file = windows ? "codex.exe" : "codex";
        var directories = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(directory => directory.Trim('"')).Where(Path.IsPathFullyQualified).ToList();
        foreach (var directory in directories)
        {
            var path = Path.Combine(directory, file);
            if (File.Exists(path))
                return (path, null);
        }
        if (windows)
        {
            var desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "OpenAI", "Codex", "bin", file);
            if (File.Exists(desktop))
                return (desktop, null);

            var node = directories.Select(directory => Path.Combine(directory, "node.exe")).FirstOrDefault(File.Exists);
            if (node is not null)
            {
                var npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm");
                foreach (var directory in directories.Append(npm))
                {
                    var script = Path.Combine(directory, "node_modules", "@openai", "codex", "bin", "codex.js");
                    if (File.Exists(script))
                        return (node, script);
                }
            }
        }
        return null;
    }
}
