using System;

namespace SpankyhoOptimizer.Services;

internal static partial class TaskSchedulerComService
{
    // One place resolves the ProgID and its Czech failure text, so every
    // scheduled-task path reports the same error.
    private static object CreateScheduleService() =>
        Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: false)
            ?? throw new PlatformNotSupportedException("Task Scheduler COM není dostupný."))
        ?? throw new InvalidOperationException("Task Scheduler COM nelze vytvořit.");

    // Schedule.Service must be created, connected and released around every
    // single-task call; keep that exact sequence in one place for both partials.
    private sealed class TaskComSession : IDisposable
    {
        private TaskComSession(string taskName) => TaskName = taskName;

        internal string TaskName { get; }
        internal string FolderPath { get; private set; } = "\\";
        internal object? Service { get; private set; }
        internal object? Folder { get; private set; }

        internal static TaskComSession Open(string path, out dynamic folder)
        {
            int split = path.LastIndexOf('\\');
            var session = new TaskComSession(path[(split + 1)..]);
            session.FolderPath = split <= 0 ? "\\" : path[..split];
            try
            {
                session.Service = CreateScheduleService();
                dynamic service = session.Service;
                service.Connect();
                session.Folder = service.GetFolder(session.FolderPath);
                folder = session.Folder;
                return session;
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            Release(Folder);
            Release(Service);
            Folder = null;
            Service = null;
        }
    }
}
