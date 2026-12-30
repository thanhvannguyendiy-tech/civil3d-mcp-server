using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: ExtensionApplication(typeof(Civil3DMcpBridge.BridgePlugin))]
[assembly: CommandClass(typeof(Civil3DMcpBridge.BridgePlugin))]

namespace Civil3DMcpBridge
{
    internal sealed class UiDispatcherControl : Control
    {
        public UiDispatcherControl()
        {
            this.CreateControl();
        }
    }

    public sealed class BridgePlugin : IExtensionApplication
    {
        public const string BridgeVersion = "1.2.0";
        private static int _port = 18765;
        private static UiDispatcherControl _dispatcher;
        private static TcpListener _listener;
        private static Thread _acceptThread;
        private static volatile bool _running;
        private static long _requestCount;
        private static DateTime _startedUtc;
        private static readonly object _lifecycleLock = new object();

        public static int Port { get { return _port; } }
        public static bool IsRunning { get { return _running; } }
        public static long RequestCount { get { return Interlocked.Read(ref _requestCount); } }
        public static DateTime StartedUtc { get { return _startedUtc; } }

        public void Initialize()
        {
            string portEnv = Environment.GetEnvironmentVariable("CIVIL3D_MCP_PORT");
            int parsedPort;
            if (!string.IsNullOrWhiteSpace(portEnv) && int.TryParse(portEnv, out parsedPort) && parsedPort > 1024 && parsedPort < 65535)
            {
                _port = parsedPort;
            }

            try
            {
                _dispatcher = new UiDispatcherControl();
                IntPtr handle = _dispatcher.Handle;
                if (handle == IntPtr.Zero)
                {
                    WriteEditorMessage("[Civil3D-MCP] Warning: UI dispatcher handle was not created.");
                }
                ActivityOverlay.Initialize(_dispatcher);
            }
            catch (System.Exception ex)
            {
                WriteEditorMessage("[Civil3D-MCP] Failed to initialize UI dispatcher: " + ex.Message);
                return;
            }

            string err;
            if (StartServer(out err))
            {
                WriteEditorMessage(string.Format("[Civil3D-MCP] Bridge v{0} listening on 127.0.0.1:{1} (Commands: MCPSTATUS, MCPSTART, MCPSTOP).", BridgeVersion, _port));
            }
            else
            {
                WriteEditorMessage("[Civil3D-MCP] Autostart skipped: " + err);
            }
        }

        public void Terminate()
        {
            ActivityOverlay.Shutdown();
            StopServer();
            try
            {
                if (_dispatcher != null && !_dispatcher.IsDisposed)
                {
                    _dispatcher.Dispose();
                }
            }
            catch
            {
            }
        }

        private static bool StartServer(out string errorMessage)
        {
            errorMessage = null;
            lock (_lifecycleLock)
            {
                if (_running)
                {
                    return true;
                }
                try
                {
                    TcpListener listener = new TcpListener(IPAddress.Loopback, _port);
                    listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, false);
                    listener.Start();
                    _listener = listener;
                    _running = true;
                    _startedUtc = DateTime.UtcNow;

                    _acceptThread = new Thread(AcceptLoop);
                    _acceptThread.IsBackground = true;
                    _acceptThread.Name = "Civil3DMcpBridge.Accept";
                    _acceptThread.Start();
                    return true;
                }
                catch (SocketException sex)
                {
                    errorMessage = string.Format("Port {0} is already in use or unavailable ({1}). Run MCPSTART after freeing port.", _port, sex.Message);
                    return false;
                }
                catch (System.Exception ex)
                {
                    errorMessage = ex.Message;
                    return false;
                }
            }
        }

        private static void StopServer()
        {
            lock (_lifecycleLock)
            {
                _running = false;
                if (_listener != null)
                {
                    try { _listener.Stop(); } catch { }
                    _listener = null;
                }
            }
        }

        private static void AcceptLoop()
        {
            while (_running)
            {
                TcpClient client = null;
                try
                {
                    TcpListener listener = _listener;
                    if (listener == null)
                    {
                        break;
                    }
                    client = listener.AcceptTcpClient();
                }
                catch (SocketException)
                {
                    if (!_running) break;
                    Thread.Sleep(50);
                    continue;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch
                {
                    if (!_running) break;
                    continue;
                }

                if (client != null)
                {
                    ThreadPool.QueueUserWorkItem(HandleClient, client);
                }
            }
        }

        private static void HandleClient(object state)
        {
            TcpClient client = state as TcpClient;
            if (client == null)
            {
                return;
            }
            try
            {
                client.NoDelay = true;
                using (client)
                using (NetworkStream stream = client.GetStream())
                using (StreamReader reader = new StreamReader(stream, new UTF8Encoding(false), false, 65536, true))
                using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false), 65536, true))
                {
                    writer.NewLine = "\n";
                    string line;
                    while (_running && (line = reader.ReadLine()) != null)
                    {
                        if (string.IsNullOrWhiteSpace(line))
                        {
                            continue;
                        }
                        string responseJson = ProcessRawRequest(line);
                        writer.WriteLine(responseJson);
                        writer.Flush();
                    }
                }
            }
            catch
            {
                // Client disconnected or closed stream cleanly.
            }
        }

        private static string ProcessRawRequest(string rawJson)
        {
            string reqId = "";
            try
            {
                Dictionary<string, object> req = JsonHelper.DeserializeDict(rawJson);
                reqId = JsonHelper.GetString(req, "id", "");
                string action = JsonHelper.RequireString(req, "action").Trim().ToLowerInvariant();
                Dictionary<string, object> parameters = JsonHelper.GetDict(req, "params") ?? new Dictionary<string, object>();
                int timeoutMs = JsonHelper.GetInt(req, "timeoutMs", 45000);
                if (timeoutMs < 1000) timeoutMs = 1000;
                if (timeoutMs > 300000) timeoutMs = 300000;

                Interlocked.Increment(ref _requestCount);

                object data;
                if (action == "ping")
                {
                    data = new Dictionary<string, object>
                    {
                        { "pong", true },
                        { "bridgeVersion", BridgeVersion },
                        { "pid", Process.GetCurrentProcess().Id },
                        { "port", _port },
                        { "requestCount", RequestCount },
                        { "startedUtc", _startedUtc.ToString("o") }
                    };
                }
                else if (action == "status")
                {
                    data = ExecuteOnUiThread(delegate
                    {
                        return DispatchAction(action, parameters);
                    }, timeoutMs);
                }
                else if (action == "export_view_image")
                {
                    data = ExecuteOnUiThread(delegate
                    {
                        ActivityOverlay.HideForCapture();
                        return DispatchAction(action, parameters);
                    }, timeoutMs);
                }
                else
                {
                    bool isWrite = IsWriteAction(action);
                    bool succeeded = false;
                    ActivityOverlay.BeginActivity(action, isWrite);
                    try
                    {
                        if (action == "run_lisp")
                        {
                            data = ExecuteLispAsync(parameters, timeoutMs);
                        }
                        else if (action == "open_drawing" || action == "new_drawing")
                        {
                            data = ExecuteInAppContext(action, parameters, timeoutMs);
                        }
                        else
                        {
                            data = ExecuteOnUiThread(delegate
                            {
                                return DispatchAction(action, parameters);
                            }, timeoutMs);
                        }
                        succeeded = true;
                    }
                    finally
                    {
                        ActivityOverlay.EndActivity(action, isWrite, succeeded);
                    }
                }

                Dictionary<string, object> okResp = new Dictionary<string, object>
                {
                    { "id", reqId },
                    { "ok", true },
                    { "data", data }
                };
                return JsonHelper.Serialize(okResp);
            }
            catch (System.Exception ex)
            {
                Dictionary<string, object> errResp = new Dictionary<string, object>
                {
                    { "id", reqId },
                    { "ok", false },
                    { "error", ex.Message },
                    { "errorType", ex.GetType().Name }
                };
                return JsonHelper.Serialize(errResp);
            }
        }

        private static object ExecuteOnUiThread(Func<object> work, int timeoutMs)
        {
            if (_dispatcher == null || _dispatcher.IsDisposed)
            {
                throw new InvalidOperationException("Civil 3D UI dispatcher is not initialized.");
            }

            object result = null;
            System.Exception captured = null;
            using (ManualResetEventSlim done = new ManualResetEventSlim(false))
            {
                _dispatcher.BeginInvoke((MethodInvoker)delegate
                {
                    try
                    {
                        result = work();
                    }
                    catch (System.Exception ex)
                    {
                        captured = ex;
                    }
                    finally
                    {
                        done.Set();
                    }
                });

                if (!done.Wait(timeoutMs))
                {
                    throw new TimeoutException(string.Format(
                        "Civil 3D did not respond within {0} ms. Check if Civil 3D has an open modal dialog or active command prompt.",
                        timeoutMs));
                }
            }

            if (captured != null)
            {
                throw captured;
            }
            return result;
        }

        private static object ExecuteInAppContext(string action, Dictionary<string, object> parameters, int timeoutMs)
        {
            if (_dispatcher == null || _dispatcher.IsDisposed)
            {
                throw new InvalidOperationException("Civil 3D UI dispatcher is not initialized.");
            }

            object result = null;
            System.Exception captured = null;
            using (ManualResetEventSlim done = new ManualResetEventSlim(false))
            {
                _dispatcher.BeginInvoke((MethodInvoker)delegate
                {
                    try
                    {
                        AcadApp.DocumentManager.ExecuteInApplicationContext(delegate(object userData)
                        {
                            try
                            {
                                if (action == "open_drawing")
                                {
                                    result = DrawingHandlers.OpenDrawing(parameters);
                                }
                                else if (action == "new_drawing")
                                {
                                    result = DrawingHandlers.NewDrawing(parameters);
                                }
                            }
                            catch (System.Exception innerEx)
                            {
                                captured = innerEx;
                            }
                            finally
                            {
                                done.Set();
                            }
                        }, null);
                    }
                    catch (System.Exception ex)
                    {
                        captured = ex;
                        done.Set();
                    }
                });

                if (!done.Wait(timeoutMs))
                {
                    throw new TimeoutException(string.Format(
                        "Civil 3D did not complete '{0}' within {1} ms. Check for modal dialogs in Civil 3D.",
                        action, timeoutMs));
                }
            }

            if (captured != null)
            {
                throw captured;
            }
            return result;
        }

        private static object ExecuteLispAsync(Dictionary<string, object> parameters, int timeoutMs)
        {
            Dictionary<string, object> prep = (Dictionary<string, object>)ExecuteOnUiThread(delegate
            {
                Dictionary<string, object> dryRunResp;
                SafetyGuards.ValidateAndPrepareWrite("run_lisp", parameters, out dryRunResp);
                if (dryRunResp != null)
                {
                    return dryRunResp;
                }
                return DrawingHandlers.PrepareAndLaunchLisp(parameters);
            }, Math.Min(timeoutMs, 15000));

            if (JsonHelper.GetBool(prep, "dryRun", false))
            {
                return prep;
            }

            string outFile = JsonHelper.GetString(prep, "outFile", "");
            string doneFile = JsonHelper.GetString(prep, "doneFile", "");
            string wrapperFile = JsonHelper.GetString(prep, "wrapperFile", "");
            bool waitForResult = JsonHelper.GetBool(parameters, "waitForResult", true);

            if (!waitForResult)
            {
                return new Dictionary<string, object>
                {
                    { "queued", true },
                    { "waited", false },
                    { "note", "LISP expression dispatched asynchronously to AutoCAD command queue." }
                };
            }

            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (File.Exists(doneFile))
                {
                    break;
                }
                Thread.Sleep(50);
            }

            bool completed = File.Exists(doneFile);
            string output = "";
            if (File.Exists(outFile))
            {
                try { output = File.ReadAllText(outFile, Encoding.UTF8); } catch { }
            }

            TryDeleteFile(wrapperFile);
            TryDeleteFile(outFile);
            TryDeleteFile(doneFile);

            if (!completed)
            {
                throw new TimeoutException(string.Format(
                    "LISP execution timed out after {0} ms. Ensure Civil 3D is idle (press ESC if a command is waiting for input).",
                    timeoutMs));
            }

            string status = "ok";
            string payload = output;
            int newlineIdx = output.IndexOf('\n');
            if (newlineIdx >= 0)
            {
                status = output.Substring(0, newlineIdx).Trim();
                payload = output.Substring(newlineIdx + 1).Trim();
            }

            if (status == "ERROR")
            {
                throw new InvalidOperationException("AutoLISP error: " + payload);
            }

            return new Dictionary<string, object>
            {
                { "completed", true },
                { "elapsedMs", sw.ElapsedMilliseconds },
                { "result", payload }
            };
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }

        private static object DispatchAction(string action, Dictionary<string, object> p)
        {
            Document activeDoc = AcadApp.DocumentManager.MdiActiveDocument;
            if (activeDoc != null && activeDoc.Database != null)
            {
                Autodesk.AutoCAD.DatabaseServices.HostApplicationServices.WorkingDatabase = activeDoc.Database;
            }

            Dictionary<string, object> dryRunResp;
            SafetyGuards.ValidateAndPrepareWrite(action, p, out dryRunResp);
            if (dryRunResp != null)
            {
                return dryRunResp;
            }

            switch (action)
            {
                // Drawing & AutoCAD handlers
                case "status": return DrawingHandlers.GetStatus();
                case "get_drawing_summary": return DrawingHandlers.GetDrawingSummary();
                case "save_drawing": return DrawingHandlers.SaveDrawing(p);
                case "zoom": return DrawingHandlers.Zoom(p);
                case "list_layers": return DrawingHandlers.ListLayers(p);
                case "create_or_update_layer": return DrawingHandlers.CreateOrUpdateLayer(p);
                case "query_entities": return DrawingHandlers.QueryEntities(p);
                case "get_selection": return DrawingHandlers.GetSelection(p);
                case "draw_entities": return DrawingHandlers.DrawEntities(p);
                case "modify_entities": return DrawingHandlers.ModifyEntities(p);
                case "send_command": return DrawingHandlers.SendCommand(p);
                case "export_view_image": return DrawingHandlers.ExportViewImage(p);

                // Civil 3D handlers
                case "list_styles": return CivilHandlers.ListStyles();
                case "list_cogo_points": return CivilHandlers.ListCogoPoints(p);
                case "create_cogo_points": return CivilHandlers.CreateCogoPoints(p);
                case "list_point_groups": return CivilHandlers.ListPointGroups();
                case "create_point_group": return CivilHandlers.CreatePointGroup(p);
                case "list_surfaces": return CivilHandlers.ListSurfaces();
                case "create_tin_surface": return CivilHandlers.CreateTinSurface(p);
                case "sample_surface_elevation": return CivilHandlers.SampleSurfaceElevation(p);
                case "create_volume_surface": return CivilHandlers.CreateVolumeSurface(p);
                case "list_alignments": return CivilHandlers.ListAlignments();
                case "get_alignment_geometry": return CivilHandlers.GetAlignmentGeometry(p);
                case "create_alignment": return CivilHandlers.CreateAlignment(p);
                case "station_offset_convert": return CivilHandlers.StationOffsetConvert(p);
                case "list_profiles": return CivilHandlers.ListProfiles(p);
                case "create_surface_profile": return CivilHandlers.CreateSurfaceProfile(p);
                case "create_layout_profile": return CivilHandlers.CreateLayoutProfile(p);
                case "list_corridors": return CivilHandlers.ListCorridors();
                case "list_pipe_networks": return CivilHandlers.ListPipeNetworks();
                case "list_feature_lines": return CivilHandlers.ListFeatureLines(p);

                default:
                    throw new NotSupportedException(string.Format("Unknown bridge action: '{0}'.", action));
            }
        }

        private static void WriteEditorMessage(string message)
        {
            try
            {
                Document doc = AcadApp.DocumentManager.MdiActiveDocument;
                if (doc != null && doc.Editor != null)
                {
                    doc.Editor.WriteMessage("\n" + message + "\n");
                }
            }
            catch
            {
            }
        }

        private static bool IsWriteAction(string action)
        {
            if (action.StartsWith("create_")) return true;
            switch (action)
            {
                case "draw_entities":
                case "modify_entities":
                case "run_lisp":
                case "send_command":
                case "save_drawing":
                case "open_drawing":
                case "new_drawing":
                    return true;
                default:
                    return false;
            }
        }

        [CommandMethod("MCPSTATUS")]
        public void CmdMcpStatus()
        {
            WriteEditorMessage(string.Format(
                "[Civil3D-MCP] v{0} | Running={1} | Endpoint=127.0.0.1:{2} | Requests={3} | HUD={4} | PID={5}",
                BridgeVersion, _running, _port, RequestCount, ActivityOverlay.IsEnabled, Process.GetCurrentProcess().Id));
        }

        [CommandMethod("MCPHUD")]
        public void CmdMcpHud()
        {
            bool enabled = ActivityOverlay.ToggleEnabled();
            WriteEditorMessage(string.Format(
                "[Civil3D-MCP] In-CAD Activity HUD is now {0}.",
                enabled ? "ENABLED" : "DISABLED (hidden)"));
        }

        [CommandMethod("MCPSTART")]
        public void CmdMcpStart()
        {
            string err;
            if (StartServer(out err))
            {
                WriteEditorMessage(string.Format("[Civil3D-MCP] Started on 127.0.0.1:{0}.", _port));
            }
            else
            {
                WriteEditorMessage("[Civil3D-MCP] Failed to start: " + err);
            }
        }

        [CommandMethod("MCPSTOP")]
        public void CmdMcpStop()
        {
            StopServer();
            WriteEditorMessage("[Civil3D-MCP] Stopped.");
        }
    }
}
