using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace TranslationEditor
{
    public partial class McpServer : IDisposable
    {
        //
        // Transport Constants
        //

        private const int MaxRequestBodyBytes = 4 * 1024 * 1024;

        //
        // Internal Data
        //

        private readonly object _sync = new object();
        private readonly UnrealDocument _document;
        private readonly Action<string> _log;
        private ServerRun _run;

        //
        // Public Info
        //

        public bool IsRunning
        {
            get
            {
                ServerRun run = _run;
                return run != null && run.IsAccepting;
            }
        }

        public int Port { get; private set; }

        //
        // Public Static Interface
        //

        public static string BuildUrl(int port)
        {
            return string.Format("http://localhost:{0}/mcp", port);
        }

        //
        // Constructors and destructor
        //

        public McpServer(UnrealDocument document, Action<string> log = null)
        {
            if (document == null)
                throw new ArgumentNullException("document");
            _document = document;
            _log = log;
        }

        public void Dispose()
        {
            Stop();
        }

        //
        // Start and Stop Interface
        //

        public void Start(int port)
        {
            lock (_sync)
            {
                StopRun();

                var listener = new HttpListener();
                // Loopback-only prefix: no URL ACL is needed and the app does not require elevation.
                listener.Prefixes.Add(BuildUrl(port) + "/");
                var cts = new CancellationTokenSource();
                try
                {
                    listener.Start();
                }
                catch
                {
                    listener.Close();
                    cts.Dispose();
                    throw;
                }

                var run = new ServerRun(listener, cts, port);
                _run = run;
                Port = port;
                run.AcceptTask = AcceptLoopAsync(run);
                Log("Listening on " + BuildUrl(port));
            }
        }

        public void Stop()
        {
            lock (_sync)
            {
                StopRun();
            }
        }

        private void StopRun()
        {
            ServerRun run = _run;
            if (run == null)
                return;

            _run = null;
            run.Cts.Cancel();
            try { run.Listener.Close(); } catch { }

            // Do not block the UI thread (it may be needed by an in-flight tool call).
            Task.Run(() => StopRunAsync(run));
        }

        private async Task StopRunAsync(ServerRun run)
        {
            await run.DrainAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            Log("Stopped");
        }

        //
        // Accept Loop
        //

        private async Task AcceptLoopAsync(ServerRun run)
        {
            try
            {
                while (!run.Token.IsCancellationRequested)
                {
                    HttpListenerContext context;
                    try
                    {
                        context = await run.Listener.GetContextAsync().ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        if (!run.Token.IsCancellationRequested)
                            Log("Accept failed: " + ex.Message);
                        break;
                    }

                    if (run.Token.IsCancellationRequested)
                    {
                        try { context.Response.Abort(); } catch { }
                        break;
                    }

                    run.Track(HandleRequestAsync(run, context));
                }
            }
            finally
            {
                run.MarkStopped();
                if (!run.Token.IsCancellationRequested)
                {
                    try { run.Listener.Close(); } catch { }
                }
            }
        }

        private void Log(string message)
        {
            try
            {
                if (_log != null)
                    _log(message);
                else
                    Trace.WriteLine("[MCP] " + message);
            }
            catch { }
        }

        //
        // Server Run
        //

        private sealed class ServerRun
        {
            private readonly object _tasksLock = new object();
            private readonly HashSet<Task> _tasks = new HashSet<Task>();
            private volatile bool _accepting = true;

            public HttpListener Listener { get; }
            public CancellationTokenSource Cts { get; }
            public int Port { get; }
            public Task AcceptTask { get; set; }
            public CancellationToken Token => Cts.Token;
            public bool IsAccepting => _accepting;

            public ServerRun(HttpListener listener, CancellationTokenSource cts, int port)
            {
                Listener = listener;
                Cts = cts;
                Port = port;
            }

            public void MarkStopped()
            {
                _accepting = false;
            }

            public void Track(Task task)
            {
                if (task.IsCompleted)
                    return;

                lock (_tasksLock)
                    _tasks.Add(task);
                task.ContinueWith(completed =>
                {
                    lock (_tasksLock)
                        _tasks.Remove(completed);
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }

            public async Task DrainAsync(TimeSpan timeout)
            {
                if (AcceptTask != null)
                {
                    try { await AcceptTask.ConfigureAwait(false); } catch { }
                }

                Task[] pending;
                lock (_tasksLock)
                {
                    pending = new Task[_tasks.Count];
                    _tasks.CopyTo(pending);
                }

                if (pending.Length > 0)
                {
                    Task all = Task.WhenAll(pending);
                    await Task.WhenAny(all, Task.Delay(timeout)).ConfigureAwait(false);
                }

                Cts.Dispose();
            }
        }
    }
}
