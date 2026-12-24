#nullable disable
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

// http://blogs.microsoft.co.il/arik/2010/05/28/wpf-single-instance-application/
// modified for Ray: SID + SessionId isolation, current-user PipeSecurity ACL, and bounded wake handshake
namespace Ray.App.Internal.Hosting
{
    public interface ISingleInstanceApp
    {
        void OnSecondAppStarted();
    }

    public static class SingleInstance<TApplication> where TApplication : Application, ISingleInstanceApp
    {
        #region Private Fields

        private static readonly string PipeNamePrefix = typeof(TApplication).Assembly.GetName().Name + ".";
        private static readonly string InstanceMutexPrefix = @"Local\" + PipeNamePrefix;
        private const int WakeConnectTimeoutMs = 1500;

        internal static Mutex SingleInstanceMutex { get; set; }
        private static CancellationTokenSource _serviceCts;

        #endregion

        #region Public Methods

        public static bool InitializeAsFirstInstance()
        {
            string scopeId = BuildUserSessionScopeId();
            string mutexName = InstanceMutexPrefix + scopeId;
            string channelName = PipeNamePrefix + scopeId;

            SingleInstanceMutex = new Mutex(true, mutexName, out var firstInstance);
            if (firstInstance)
            {
                _serviceCts = new CancellationTokenSource();
                _ = CreateRemoteServiceAsync(channelName, _serviceCts.Token);
                return true;
            }
            else
            {
                // Bounded synchronous wake handshake so the second process does not exit before waking the primary instance.
                SignalFirstInstance(channelName);
                return false;
            }
        }

        public static void Cleanup()
        {
            try
            {
                _serviceCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed
            }
            finally
            {
                _serviceCts?.Dispose();
                _serviceCts = null;
            }

            try
            {
                SingleInstanceMutex?.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Mutex was not owned on this thread
            }
            finally
            {
                SingleInstanceMutex?.Dispose();
                SingleInstanceMutex = null;
            }
        }

        #endregion

        #region Private Methods

        private static string BuildUserSessionScopeId()
        {
            using var identity = WindowsIdentity.GetCurrent();
            string sid = identity.User?.Value ?? Environment.UserName;
            int sessionId = Process.GetCurrentProcess().SessionId;
            return $"{sid}.{sessionId}";
        }

        private static NamedPipeServerStream CreateSecuredPipeServer(string channelName)
        {
            using var identity = WindowsIdentity.GetCurrent();
            var userSid = identity.User;
            if (userSid != null)
            {
                var security = new PipeSecurity();
                security.AddAccessRule(new PipeAccessRule(
                    userSid,
                    PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance,
                    AccessControlType.Allow));

                return NamedPipeServerStreamAcl.Create(
                    channelName,
                    PipeDirection.In,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,
                    inBufferSize: 16,
                    outBufferSize: 0,
                    security);
            }

            // The listener can be unavailable without changing the current-user ACL requirement.
            throw new UnauthorizedAccessException("A user SID is required for activation.");
        }

        private static async Task CreateRemoteServiceAsync(string channelName, CancellationToken cancellationToken)
        {
            try
            {
                using var pipeServer = CreateSecuredPipeServer(channelName);
                while (!cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        await pipeServer.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                        // Only a fixed-length Show message may request activation.
                        var buffer = new byte[4];
                        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        readCts.CancelAfter(TimeSpan.FromMilliseconds(300));
                        try
                        {
                            await pipeServer.ReadExactlyAsync(buffer, readCts.Token).ConfigureAwait(false);
                            if (!buffer.AsSpan().SequenceEqual("Show"u8)) continue;
                        }
                        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                        {
                            continue;
                        }

                        var dispatcher = Application.Current?.Dispatcher;
                        if (dispatcher != null && !dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
                        {
                            _ = dispatcher.BeginInvoke(new Action(ActivateFirstInstance));
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                    catch (IOException)
                    {
                        // Ignore transient client disconnects
                    }
                    finally
                    {
                        if (pipeServer.IsConnected)
                        {
                            try
                            {
                                pipeServer.Disconnect();
                            }
                            catch (ObjectDisposedException)
                            {
                                // Pipe already disposed
                            }
                            catch (IOException)
                            {
                                // Transient disconnect error
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Expected during application shutdown
            }
            catch (ObjectDisposedException)
            {
                // Expected during application shutdown
            }
            catch (Exception)
            {
                // Keep background single-instance listener failure-safe and non-fatal
            }
        }

        private static void SignalFirstInstance(string channelName)
        {
            try
            {
                using var pipeClient = new NamedPipeClientStream(".", channelName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                pipeClient.Connect(WakeConnectTimeoutMs);
                pipeClient.Write("Show"u8);
                pipeClient.Flush();
            }
            catch (TimeoutException)
            {
                // Primary instance busy or shutting down
            }
            catch (IOException)
            {
                // Pipe closed mid-handshake
            }
            catch (UnauthorizedAccessException)
            {
                // ACL denied (e.g., elevated vs non-elevated mismatch)
            }
        }

        private static void ActivateFirstInstance()
        {
            if (Application.Current == null)
            {
                return;
            }

            ((TApplication)Application.Current).OnSecondAppStarted();
        }

        #endregion
    }
}
