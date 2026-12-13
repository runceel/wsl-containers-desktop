namespace WslContainersDesktop.Application.Ports;

/// <summary>A TTY session accepting terminal data without line editing or newline insertion.</summary>
public interface IContainerTerminalSession : IContainerExecSession
{
    /// <summary>Writes ordered terminal input, including control characters, unchanged.</summary>
    Task WriteInputAsync(string input, CancellationToken cancellationToken = default);

    /// <summary>Changes the terminal dimensions in character cells.</summary>
    Task ResizeAsync(int columns, int rows, CancellationToken cancellationToken = default);
}
