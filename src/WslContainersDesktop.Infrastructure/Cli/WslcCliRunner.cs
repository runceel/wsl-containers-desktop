using System.Diagnostics;
using System.Text;
using WslContainersDesktop.Application.Ports;

namespace WslContainersDesktop.Infrastructure.Cli;

/// <summary>
/// <c>wslc</c> CLI（既定）または任意の実行可能ファイルをプロセスとして起動する
/// <see cref="IWslcCliRunner"/> の実装。
/// </summary>
public sealed class WslcCliRunner : IWslcCliRunner
{
    private readonly IWslcProcessFactory _processFactory;
    private readonly CliProcessExecutor _cliProcessExecutor;

    public WslcCliRunner(string executablePath = "wslc")
        : this(new WslcProcessFactory(), executablePath)
    {
    }

    public WslcCliRunner(IWslcProcessFactory processFactory, string executablePath = "wslc")
    {
        _processFactory = processFactory;
        _cliProcessExecutor = new CliProcessExecutor();
        ExecutablePath = executablePath;
    }

    /// <summary>
    /// 実行対象の実行可能ファイルパス（既定は <c>"wslc"</c>）。
    /// </summary>
    public string ExecutablePath { get; }

    public async Task<CliResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = ExecutablePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            // wslcは日本語メッセージをUTF-8で出力するため、標準出力/標準エラーの
            // デコードにもUTF-8を明示的に使用する。
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        // シェル解釈を経由せず、各引数をargvとしてそのまま渡すことで
        // スペースや特殊文字を含む値でもコマンドインジェクションの懸念なく渡せる。
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return await _cliProcessExecutor.ExecuteAsync(startInfo, cancellationToken);
    }

    public async IAsyncEnumerable<string> StreamLinesAsync(
        IReadOnlyList<string> arguments,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var process = _processFactory.Create(ExecutablePath, arguments);
        await process.StartAsync(cancellationToken);

        try
        {
            await foreach (var line in process.ReadLinesAsync(cancellationToken))
            {
                yield return line;
            }
        }
        finally
        {
            process.Kill();
            process.Dispose();
        }
    }

    public async Task<IContainerExecSession> OpenInteractiveAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
    {
        var process = _processFactory.CreateInteractive(ExecutablePath, arguments);
        try
        {
            await process.StartAsync(cancellationToken);
            return new WslcContainerExecSession(process);
        }
        catch (Exception startupError)
        {
            List<Exception> failures = [startupError];
            try
            {
                if (process is IWslcTerminalProcess terminal) await terminal.CloseAsync().ConfigureAwait(false);
                else process.Kill();
            }
            catch (Exception cleanupError) { failures.Add(cleanupError); }
            try { process.Dispose(); }
            catch (Exception disposeError) { failures.Add(disposeError); }
            if (failures.Count > 1) throw new AggregateException(failures);
            throw;
        }
    }
}
