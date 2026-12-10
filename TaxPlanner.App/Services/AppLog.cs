using System.Diagnostics;
using System.IO;
using System.Threading;

namespace TaxPlanner.App.Services;

internal enum AppLogEvent
{
    Started,
    StartupFailed,
    UiUnhandledException,
    BackgroundUnhandledException,
    AutomaticBackupFailed,
}

internal sealed class AppLog
{
    private readonly Lock writeLock = new();

    // 자유 입력값이나 예외 객체를 받을 수 없도록 기록 형식을 고정한다.
    public void Write(AppLogEvent logEvent)
    {
        var timestamp = DateTimeOffset.UtcNow;
        var level = logEvent == AppLogEvent.Started ? "INFO" : "ERROR";
        var entry = FormattableString.Invariant($"{timestamp:O} {level} {logEvent}");
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        if (string.IsNullOrEmpty(localData))
        {
            Trace.WriteLine(entry);
            return;
        }

        var directory = Path.Combine(localData, "TaxPlanner", "Logs");
        var fileName = FormattableString.Invariant($"app-{timestamp:yyyy-MM-dd}.log");

        lock (writeLock)
        {
            try
            {
                Directory.CreateDirectory(directory);
                File.AppendAllText(Path.Combine(directory, fileName), entry + Environment.NewLine);
            }
            catch (IOException)
            {
                Trace.WriteLine(entry);
            }
            catch (UnauthorizedAccessException)
            {
                Trace.WriteLine(entry);
            }
        }
    }
}
