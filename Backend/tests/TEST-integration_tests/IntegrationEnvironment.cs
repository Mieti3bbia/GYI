using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Npgsql;

namespace FYI.IntegrationTests;

/// <summary>Starts and disposes the isolated PostgreSQL and ASP.NET Core processes used by the integration suite.</summary>
internal sealed class IntegrationEnvironment : IAsyncDisposable
{
    // The fixture uses this exact name during cleanup, including after a partially successful startup.
    private readonly string containerName = $"gyi-integration-{Guid.NewGuid():N}";
    private Process? backend;

    /// <summary>The loopback address reported by the running test API.</summary>
    internal Uri Address { get; private set; } = null!;
    /// <summary>A data source connected to this fixture's container for reset, setup, and assertions.</summary>
    internal NpgsqlDataSource Database { get; private set; } = null!;

    /// <summary>Starts PostgreSQL first and releases partial resources if either service fails to start.</summary>
    internal static async Task<IntegrationEnvironment> StartAsync()
    {
        var environment = new IntegrationEnvironment();
        try
        {
            var connectionString = await environment.StartPostgresAsync();
            await environment.StartBackendAsync(connectionString);
            return environment;
        }
        catch
        {
            try
            {
                await environment.DisposeAsync();
            }
            catch (Exception cleanupError)
            {
                Console.Error.WriteLine($"Integration fixture cleanup failed: {cleanupError.Message}");
            }
            throw;
        }
    }

    /// <summary>Starts a dedicated container and waits until its generated credentials can open a connection.</summary>
    /// <returns>The full connection string required by the child API process.</returns>
    private async Task<string> StartPostgresAsync()
    {
        var password = Guid.NewGuid().ToString("N");
        var image = Environment.GetEnvironmentVariable("GYI_TEST_POSTGRES_IMAGE") ?? "postgres:17";
        await DockerAsync(
            ["run", "--detach", "--rm", "--name", containerName, "--publish", "127.0.0.1::5432",
             "--env", "POSTGRES_DB=gyi_integration", "--env", "POSTGRES_PASSWORD", image], password);
        // Let Docker select the host port so two runs can provision independent containers.
        var binding = (await DockerAsync(["port", containerName, "5432/tcp"])).Trim();
        const string prefix = "127.0.0.1:";
        if (!binding.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(binding.AsSpan(prefix.Length), CultureInfo.InvariantCulture, out var port))
        {
            throw new InvalidOperationException($"Unexpected PostgreSQL port binding: {binding}");
        }

        var connection = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = port,
            Database = "gyi_integration",
            Username = "postgres",
            Password = password,
            SslMode = SslMode.Disable,
            Timeout = 2,
            CommandTimeout = 10
        };
        // Keep the original credentials for the API because Npgsql can redact the data source's connection string.
        var connectionString = connection.ConnectionString;
        Database = NpgsqlDataSource.Create(connectionString);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        try
        {
            while (true)
            {
                try
                {
                    await using var ready = await Database.OpenConnectionAsync(timeout.Token);
                    return connectionString;
                }
                catch (NpgsqlException) when (!timeout.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(250), timeout.Token);
                }
            }
        }
        catch (Exception error) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException($"PostgreSQL container {containerName} did not become ready.", error);
        }
    }

    /// <summary>Launches the built application in development mode with the isolated database and demo accounts.</summary>
    /// <param name="connectionString">The credentials and loopback port of the fixture container.</param>
    private async Task StartBackendAsync(string connectionString)
    {
        var bin = AppContext.BaseDirectory;
        var startInfo = CreateProcess(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            [Path.Combine(bin, "FYI.dll"), "--urls", "http://127.0.0.1:0"]);
        startInfo.WorkingDirectory = bin;
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Development";
        // ASP.NET Core normalizes connection string aliases, so clear inherited aliases before setting the fixture value.
        foreach (var key in startInfo.Environment.Keys.ToArray())
        {
            if (key.Contains("CONNSTR_", StringComparison.OrdinalIgnoreCase) ||
                key.Replace("__", ":", StringComparison.Ordinal).StartsWith("ConnectionStrings:", StringComparison.OrdinalIgnoreCase))
            {
                startInfo.Environment.Remove(key);
            }
        }
        startInfo.Environment["ConnectionStrings__Postgres"] = connectionString;
        startInfo.Environment["Demo__SeedStops"] = "false";
        startInfo.Environment["Demo__EditorPassword"] = "editor";
        startInfo.Environment["Demo__Editor2Password"] = "editor2";
        startInfo.Environment["Demo__OperatorPassword"] = "economicoperator";
        startInfo.Environment["Demo__Operator2Password"] = "economicoperator2";
        startInfo.Environment["Logging__LogLevel__Default"] = "Warning";
        startInfo.Environment["Logging__LogLevel__Microsoft.Hosting.Lifetime"] = "Information";
        startInfo.Environment["Logging__Console__FormatterOptions__ColorBehavior"] = "Disabled";

        // Kestrel binds port zero, then reports the assigned port in its startup log.
        var listening = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        var logs = new ConcurrentQueue<string>();
        var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += ReceiveLog;
        process.ErrorDataReceived += ReceiveLog;
        try
        {
            process.Start();
        }
        catch
        {
            process.Dispose();
            throw;
        }
        backend = process;
        backend.BeginOutputReadLine();
        backend.BeginErrorReadLine();

        try
        {
            await Task.WhenAny(listening.Task, backend.WaitForExitAsync()).WaitAsync(TimeSpan.FromSeconds(40));
        }
        catch (TimeoutException error)
        {
            throw new TimeoutException($"The test API did not start. {string.Join(Environment.NewLine, logs)}", error);
        }
        Address = listening.Task.IsCompletedSuccessfully
            ? await listening.Task
            : throw new InvalidOperationException($"The test API exited. {string.Join(Environment.NewLine, logs)}");

        void ReceiveLog(object sender, DataReceivedEventArgs entry)
        {
            if (entry.Data is not { } line) return;

            logs.Enqueue(line);
            const string addressPrefix = "Now listening on: ";
            var start = line.IndexOf(addressPrefix, StringComparison.Ordinal);
            if (start >= 0 && Uri.TryCreate(line[(start + addressPrefix.Length)..].Trim(), UriKind.Absolute, out var uri)
                && uri is { IsLoopback: true, Port: > 0 } && uri.Scheme == "http")
            {
                listening.TrySetResult(uri);
            }
        }
    }

    /// <summary>Resets scenario rows and restores the demo operators' notification defaults between cases.</summary>
    internal async Task ResetAsync()
    {
        // This data source is created exclusively from the suite-owned container.
        await using var reset = Database.CreateCommand("""
            TRUNCATE fyi.itinerary, fyi.stop, fyi.economic_operator_cap, fyi.economic_operator_area RESTART IDENTITY CASCADE;
            DELETE FROM fyi.users
            WHERE email NOT IN ('editor-demo@gyi.invalid', 'editor2-demo@gyi.invalid',
                                'economicoperator-demo@gyi.invalid', 'economicoperator2-demo@gyi.invalid');
            UPDATE fyi.users SET notifications_enabled = true;
            """);
        await reset.ExecuteNonQueryAsync();
    }

    /// <summary>Stops the API, releases its fixture data source, and removes the suite-owned container.</summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (backend is { } process)
            {
                using (process)
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                    }
                }
            }
        }
        finally
        {
            try
            {
                if (Database is not null) await Database.DisposeAsync();
            }
            finally
            {
                await DockerAsync(["rm", "--force", containerName], allowMissingContainer: true);
            }
        }
    }

    /// <summary>Runs a bounded Docker command and includes its diagnostic output on failure.</summary>
    /// <param name="arguments">Docker arguments passed directly to the executable.</param>
    /// <param name="password">An optional generated PostgreSQL password passed in the child process environment.</param>
    /// <param name="allowMissingContainer">Whether cleanup can succeed after Docker already removed the container.</param>
    /// <returns>The command's standard output.</returns>
    private static async Task<string> DockerAsync(string[] arguments, string? password = null,
        bool allowMissingContainer = false)
    {
        var start = CreateProcess("docker", arguments);
        if (password is not null) start.Environment["POSTGRES_PASSWORD"] = password;

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            throw new InvalidOperationException("Integration tests need Docker with Linux containers enabled.", error);
        }

        var output = process.StandardOutput.ReadToEndAsync();
        var errorOutput = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw new TimeoutException($"Docker {arguments[0]} timed out.");
        }

        var errorText = await errorOutput;
        if (process.ExitCode != 0 &&
            !(allowMissingContainer && errorText.Contains("No such container", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"Docker {arguments[0]} failed: {errorText.Trim()}");
        }
        return await output;
    }

    /// <summary>Configures a child process with separate arguments and captured output.</summary>
    private static ProcessStartInfo CreateProcess(string file, string[] arguments)
    {
        var start = new ProcessStartInfo(file)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }
}
