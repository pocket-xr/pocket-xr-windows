using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using PocketXR.Core;

namespace PocketXR.Platform;

/// <summary>
/// Listens for the head pose a separate glasses bridge sends on this PC (PoseProtocol). It only listens, only on
/// 127.0.0.1, and sends nothing. Pocket XR neither holds nor starts the bridge. Not yet tried with glasses.
/// </summary>
public sealed class PoseReader
{
    private readonly Action<Quat> onPose;
    private readonly Thread thread;
    private volatile bool stopped;
    private volatile Socket? socket;
    private volatile string note = "not started";
    private volatile string? connectedVia;

    /// <summary>What is going on, for the Glasses report.</summary>
    public string Note => note;
    public string? ConnectedVia => connectedVia;

    public PoseReader(Action<Quat> onPose)
    {
        this.onPose = onPose;
        thread = new Thread(Run) { IsBackground = true, Name = "Pocket XR glasses bridge", Priority = ThreadPriority.AboveNormal };
    }

    public void Start() => thread.Start();

    public void Stop()
    {
        stopped = true;
        socket?.Dispose();
    }

    private void Run()
    {
        string said = "";
        while (!stopped)
        {
            try
            {
                using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveTimeout = 1000 };
                socket = s;
                if (stopped) return;
                s.Bind(new IPEndPoint(IPAddress.Loopback, PoseProtocol.Port));
                note = $"waiting for a glasses bridge on 127.0.0.1:{PoseProtocol.Port}";
                Log.P($"glasses bridge: {note}");
                Listen(s);
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
                if (stopped) return;
                note = $"could not listen on 127.0.0.1:{PoseProtocol.Port}: {e.Message}";
                if (note != said) Log.P($"glasses bridge: {note}");
                said = note;
            }
            finally
            {
                connectedVia = null;
            }
            for (int i = 0; i < 30 && !stopped; i++) Thread.Sleep(100);
        }
    }

    private void Listen(Socket s)
    {
        var data = new byte[256];
        int bad = 0;
        while (!stopped)
        {
            int n;
            try
            {
                n = s.Receive(data);
            }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.TimedOut or SocketError.MessageSize)
            {
                if (e.SocketErrorCode == SocketError.TimedOut && connectedVia != null)
                {
                    connectedVia = null;
                    note = "the glasses bridge stopped sending";
                    Log.P($"glasses bridge: {note}");
                }
                continue;
            }
            if (PoseProtocol.Read(data.AsSpan(0, n)) is not Quat q)
            {
                if (bad++ == 0) Log.P($"glasses bridge: {n} bytes that are not a head pose, passed over");
                continue;
            }
            if (connectedVia == null)
            {
                connectedVia = "a glasses bridge";
                note = "head poses arriving";
                Log.P("glasses bridge: head poses arriving");
            }
            onPose(q);
        }
    }
}
