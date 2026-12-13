using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace HarmonyLink;

/// <summary>
/// The python worker that drives anDrop's Huawei Share implementation. One
/// process per app: it speaks JSON lines on stdin/stdout, exactly like the
/// bridge nekodrop uses.
/// </summary>
public sealed class WorkerClient : IDisposable
{
    private readonly Process process;
    private readonly StringBuilder errors = new();
    private readonly object gate = new();
    private bool quitting;

    public event EventHandler<JsonElement>? EventReceived;
    public event EventHandler<string>? ErrorReceived;
    public event EventHandler? Exited;

    private WorkerClient(Process p) => process = p;

    public static string ResolvePython()
    {
        var configured = Environment.GetEnvironmentVariable("HARMONYLINK_PYTHON");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured)) return configured;

        var bundled = Path.Combine(AppContext.BaseDirectory, "python", "python.exe");
        return File.Exists(bundled) ? bundled : "python";
    }

    public static WorkerClient? Start(string script, string displayName, string saveFolder, out string error)
    {
        error = string.Empty;
        if (!File.Exists(script))
        {
            error = $"找不到 worker：{script}";
            return null;
        }

        var info = new ProcessStartInfo(ResolvePython())
        {
            WorkingDirectory = Path.GetDirectoryName(script)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        info.ArgumentList.Add(script);
        info.ArgumentList.Add("--name");
        info.ArgumentList.Add(string.IsNullOrWhiteSpace(displayName) ? "鸿蒙星河互联" : displayName);
        info.ArgumentList.Add("--folder");
        info.ArgumentList.Add(saveFolder);
        info.Environment["PYTHONIOENCODING"] = "utf-8";
        info.Environment["PYTHONUNBUFFERED"] = "1";
        info.Environment["HARMONYLINK_PYDEPS"] = Path.Combine(AppContext.BaseDirectory, "vendor", "py");
        info.Environment["HARMONYLINK_DEBUG"] = "0";
            info.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HARMONYLINK_HOME")))
        {
            info.Environment["HARMONYLINK_HOME"] = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "harmonylink");
        }

        try
        {
            var p = Process.Start(info) ?? throw new InvalidOperationException("进程启动失败");
            var client = new WorkerClient(p);
            _ = Task.Run(client.ReadAsync);
            _ = Task.Run(client.ReadErrorsAsync);
            return client;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    private async Task ReadErrorsAsync()
    {
        // Drain stderr continuously: a full pipe would block the worker (and discovery with it).
        try
        {
            while (await process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (!string.IsNullOrWhiteSpace(line)) ErrorReceived?.Invoke(this, line.Trim());
            }
        }
        catch (Exception ex)
        {
            ErrorReceived?.Invoke(this, ex.Message);
        }
    }

    private async Task ReadAsync()
    {
        try
        {
            while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line) || !line.StartsWith('{')) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    EventReceived?.Invoke(this, doc.RootElement.Clone());
                }
                catch (JsonException)
                {
                    // A torn line means the worker is confused; surface it.
                    ErrorReceived?.Invoke(this, line);
                }
            }
        }
        catch (Exception ex)
        {
            ErrorReceived?.Invoke(this, ex.Message);
        }

        if (!quitting) Exited?.Invoke(this, EventArgs.Empty);
    }

    public void Send(string json)
    {
        lock (gate)
        {
            try
            {
                process.StandardInput.Write(json);
                process.StandardInput.Write('\n');
                process.StandardInput.Flush();
            }
            catch (Exception)
            {
                // A dead worker is reported by Exited; writing into it is a no-op.
            }
        }
    }

    public void Look(bool on) => Send("{\"do\":\"look\",\"on\":" + (on ? "true" : "false") + "}");

    public void Answer(string id, bool accept) =>
        Send("{\"do\":\"answer\",\"id\":" + Quote(id) + ",\"accept\":" + (accept ? "true" : "false") + "}");

    public void Cancel(string id) => Send("{\"do\":\"cancel\",\"id\":" + Quote(id) + "}");

    public void SendFiles(string peer, string job, IEnumerable<string> files)
    {
        var list = new StringBuilder();
        foreach (var file in files)
        {
            if (list.Length > 0) list.Append(',');
            list.Append(Quote(file));
        }
        Send("{\"do\":\"send\",\"id\":" + Quote(job) + ",\"peer\":" + Quote(peer) + ",\"files\":[" + list + "]}");
    }

    private static string Quote(string value) => JsonSerializer.Serialize(value);

    public void Dispose()
    {
        quitting = true;
        try
        {
            if (!process.HasExited)
            {
                Send("{\"do\":\"quit\"}");
                if (!process.WaitForExit(3000)) process.Kill(true);
            }
        }
        catch (Exception)
        {
            // Already gone.
        }
        process.Dispose();
    }
}
