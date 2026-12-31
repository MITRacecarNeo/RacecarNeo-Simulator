using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// PythonInterface packet validation and async (port 5064) connection handling over loopback.
/// Requires UDP ports 5064 and 5065 to be free.
/// </summary>
public class PythonInterfaceTests
{
    private const int asyncPort = 5064;
    private const int syncPort = 5065;
    private const byte headerError = 0;
    private const byte headerConnect = 1;
    private const byte headerPythonExit = 7;
    private const byte protocolVersion = 2;

    private PythonInterface pythonInterface;

    [SetUp]
    public void SetUp()
    {
        LevelManager.NumPlayers = 1;
    }

    [TearDown]
    public void TearDown()
    {
        this.pythonInterface?.HandleExit();
        this.pythonInterface = null;
    }

    [TestCase(new byte[] { }, false)]
    [TestCase(new byte[] { 200 }, false)]
    [TestCase(new byte[] { 5 }, true)]
    [TestCase(new byte[] { 16 }, false)]
    [TestCase(new byte[] { 16, 0 }, true)]
    [TestCase(new byte[] { 22, 0, 0, 0, 0, 0, 0, 0 }, false)]
    [TestCase(new byte[] { 22, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, true)]
    [TestCase(new byte[] { 24, 0, 0, 0 }, false)]
    [TestCase(new byte[] { 29 }, true)]
    [TestCase(new byte[] { 32 }, true)]
    [TestCase(new byte[] { 34 }, false)]
    [TestCase(new byte[] { 34, 0 }, true)]
    [TestCase(new byte[] { 34, 2, 65 }, false)]
    [TestCase(new byte[] { 34, 2, 65, 66 }, true)]
    [TestCase(new byte[] { 36 }, false)]
    public void IsWellFormed_ChecksHeaderAndLength(byte[] data, bool expected)
    {
        Assert.AreEqual(expected, PythonInterface.IsWellFormed(data));
    }

    [TestCase(33, 25)]
    [TestCase(35, 253)]
    public void IsWellFormed_ChecksFrameLength(int header, int length)
    {
        byte[] full = new byte[length];
        full[0] = (byte)header;
        byte[] short1 = new byte[length - 1];
        short1[0] = (byte)header;
        Assert.IsTrue(PythonInterface.IsWellFormed(full));
        Assert.IsFalse(PythonInterface.IsWellFormed(short1));
    }

    [Test]
    public void IsWellFormed_RejectsNull()
    {
        Assert.IsFalse(PythonInterface.IsWellFormed(null));
    }

    [Test]
    public void Connect_AssignsFirstCar()
    {
        this.pythonInterface = new PythonInterface();
        Assert.IsNull(this.pythonInterface.StartupError);

        using (UdpClient python = PythonInterfaceTests.CreatePython())
        {
            byte[] reply = this.Request(python, new byte[] { headerConnect, protocolVersion });
            CollectionAssert.AreEqual(new byte[] { headerConnect, 0 }, reply);
            CollectionAssert.AreEqual(new[] { true }, this.pythonInterface.ConnectedPrograms);
        }
    }

    [Test]
    public void Connect_SameEndpointKeepsCar()
    {
        this.pythonInterface = new PythonInterface();
        using (UdpClient python = PythonInterfaceTests.CreatePython())
        {
            this.Request(python, new byte[] { headerConnect, protocolVersion });

            // A connect inside the window is a resend of the first and gets no second reply
            PythonInterfaceTests.WaitPastConnectWindow();
            byte[] reply = this.Request(python, new byte[] { headerConnect, protocolVersion });
            CollectionAssert.AreEqual(new byte[] { headerConnect, 0 }, reply);
        }
    }

    [TestCase(1)]
    [TestCase(2)]
    public void Connect_ResentWhileBusy_GetsOneReply(int version)
    {
        // racecar_core resends connect every 0.25 s; a frame longer than that queues several
        this.pythonInterface = new PythonInterface();
        using (UdpClient python = PythonInterfaceTests.CreatePython())
        {
            PythonInterfaceTests.SendConnects(python, version, 3);
            this.pythonInterface.ProcessPendingRequests();

            byte[][] replies = PythonInterfaceTests.Replies(python);
            Assert.AreEqual(1, replies.Length, "connect replies");
            CollectionAssert.AreEqual(new byte[] { headerConnect, 0 }, replies[0]);
        }
    }

    [Test]
    public void Connect_ResentInsideWindow_GetsNoSecondReply()
    {
        this.pythonInterface = new PythonInterface();
        using (UdpClient python = PythonInterfaceTests.CreatePython())
        {
            this.Request(python, new byte[] { headerConnect, protocolVersion });
            PythonInterfaceTests.SendConnects(python, protocolVersion, 1);
            this.pythonInterface.ProcessPendingRequests();

            Assert.IsEmpty(PythonInterfaceTests.Replies(python));
            CollectionAssert.AreEqual(new[] { true }, this.pythonInterface.ConnectedPrograms);
        }
    }

    [Test]
    public void Connect_RetryAfterWindow_IsAnswered()
    {
        // The reply to the first connect may have been lost
        this.pythonInterface = new PythonInterface();
        using (UdpClient python = PythonInterfaceTests.CreatePython())
        {
            this.Request(python, new byte[] { headerConnect, protocolVersion });
            PythonInterfaceTests.WaitPastConnectWindow();
            PythonInterfaceTests.SendConnects(python, protocolVersion, 2);
            this.pythonInterface.ProcessPendingRequests();

            byte[][] replies = PythonInterfaceTests.Replies(python);
            Assert.AreEqual(1, replies.Length, "connect replies");
            CollectionAssert.AreEqual(new byte[] { headerConnect, 0 }, replies[0]);
        }
    }

    [Test]
    public void Connect_TwoProgramsInOneDrain_EachGetTheirReply()
    {
        LevelManager.NumPlayers = 2;
        this.pythonInterface = new PythonInterface();
        using (UdpClient first = PythonInterfaceTests.CreatePython())
        using (UdpClient second = PythonInterfaceTests.CreatePython())
        {
            PythonInterfaceTests.SendConnects(first, protocolVersion, 2);
            PythonInterfaceTests.SendConnects(second, protocolVersion, 2);
            this.pythonInterface.ProcessPendingRequests();

            byte[][] firstReplies = PythonInterfaceTests.Replies(first);
            byte[][] secondReplies = PythonInterfaceTests.Replies(second);
            Assert.AreEqual(1, firstReplies.Length, "first program's replies");
            Assert.AreEqual(1, secondReplies.Length, "second program's replies");
            CollectionAssert.AreEquivalent(new byte[] { 0, 1 }, new[] { firstReplies[0][1], secondReplies[0][1] });
            CollectionAssert.AreEqual(new[] { true, true }, this.pythonInterface.ConnectedPrograms);
        }
    }

    [Test]
    public void Connect_AfterExit_IsAnsweredAtOnce()
    {
        this.pythonInterface = new PythonInterface();
        using (UdpClient python = PythonInterfaceTests.CreatePython())
        {
            this.Request(python, new byte[] { headerConnect, protocolVersion });
            python.Send(new byte[] { headerPythonExit }, 1, new IPEndPoint(IPAddress.Loopback, asyncPort));
            Stopwatch timer = Stopwatch.StartNew();
            while (this.pythonInterface.ConnectedPrograms.Length > 0 && timer.ElapsedMilliseconds < 2000)
            {
                this.pythonInterface.ProcessPendingRequests();
            }

            CollectionAssert.AreEqual(new byte[] { headerConnect, 0 }, this.Request(python, new byte[] { headerConnect, protocolVersion }));
        }
    }

    [Test]
    public void Connect_NoFreeCar_AnswersEveryRequestAsBefore()
    {
        this.pythonInterface = new PythonInterface();
        using (UdpClient first = PythonInterfaceTests.CreatePython())
        using (UdpClient second = PythonInterfaceTests.CreatePython())
        {
            this.Request(first, new byte[] { headerConnect, protocolVersion });
            LogAssert.Expect(LogType.Error, new Regex("every car already has a connected program"));
            LogAssert.Expect(LogType.Error, new Regex("every car already has a connected program"));
            PythonInterfaceTests.SendConnects(second, protocolVersion, 2);
            this.pythonInterface.ProcessPendingRequests();

            byte[][] replies = PythonInterfaceTests.Replies(second);
            Assert.AreEqual(2, replies.Length, "error replies");
            CollectionAssert.AreEqual(new byte[] { headerError, 3 }, replies[1]);
        }
    }

    [Test]
    public void Connect_ReportsNoFreeCarWithTwoByteError()
    {
        this.pythonInterface = new PythonInterface();
        using (UdpClient first = PythonInterfaceTests.CreatePython())
        using (UdpClient second = PythonInterfaceTests.CreatePython())
        {
            this.Request(first, new byte[] { headerConnect, protocolVersion });
            LogAssert.Expect(LogType.Error, new Regex("every car already has a connected program"));
            byte[] reply = this.Request(second, new byte[] { headerConnect, protocolVersion });
            CollectionAssert.AreEqual(new byte[] { headerError, 3 }, reply);
        }
    }

    [Test]
    public void Connect_ReportsOutdatedPython()
    {
        this.pythonInterface = new PythonInterface();
        using (UdpClient python = PythonInterfaceTests.CreatePython())
        {
            LogAssert.Expect(LogType.Error, new Regex("outdated, incompatible version of racecar_core"));
            byte[] reply = this.Request(python, new byte[] { headerConnect, 0 });
            CollectionAssert.AreEqual(new byte[] { headerError, 4 }, reply);
        }
    }

    [Test]
    public void Connect_AcceptsVersionOne()
    {
        this.pythonInterface = new PythonInterface();
        using (UdpClient python = PythonInterfaceTests.CreatePython())
        {
            byte[] reply = this.Request(python, new byte[] { headerConnect, 1 });
            CollectionAssert.AreEqual(new byte[] { headerConnect, 0 }, reply);
        }
    }

    [Test]
    public void Connect_VersionOneWarnsOnceThatTheLibraryIsOutdated()
    {
        LevelManager.NumPlayers = 2;
        this.pythonInterface = new PythonInterface();
        using (UdpClient first = PythonInterfaceTests.CreatePython())
        using (UdpClient second = PythonInterfaceTests.CreatePython())
        {
            LogAssert.Expect(LogType.Warning, new Regex(Regex.Escape(PythonInterface.OutdatedLibraryNotice)));
            CollectionAssert.AreEqual(new byte[] { headerConnect, 0 }, this.Request(first, new byte[] { headerConnect, 1 }));

            // Reconnecting, or a second outdated program, stays connected without another notice
            PythonInterfaceTests.WaitPastConnectWindow();
            CollectionAssert.AreEqual(new byte[] { headerConnect, 0 }, this.Request(first, new byte[] { headerConnect, 1 }));
            CollectionAssert.AreEqual(new byte[] { headerConnect, 1 }, this.Request(second, new byte[] { headerConnect, 1 }));
            LogAssert.NoUnexpectedReceived();
            CollectionAssert.AreEqual(new[] { true, true }, this.pythonInterface.ConnectedPrograms);
        }
    }

    [Test]
    public void Connect_CurrentVersionDoesNotWarn()
    {
        this.pythonInterface = new PythonInterface();
        using (UdpClient python = PythonInterfaceTests.CreatePython())
        {
            this.Request(python, new byte[] { headerConnect, protocolVersion });
            LogAssert.NoUnexpectedReceived();
        }
    }

    [Test]
    public void Connect_ReportsOutdatedRacecarSim()
    {
        this.pythonInterface = new PythonInterface();
        using (UdpClient python = PythonInterfaceTests.CreatePython())
        {
            LogAssert.Expect(LogType.Error, new Regex("newer, incompatible version of racecar_core"));
            byte[] reply = this.Request(python, new byte[] { headerConnect, protocolVersion + 1 });
            CollectionAssert.AreEqual(new byte[] { headerError, 5 }, reply);
            Assert.IsEmpty(this.pythonInterface.ConnectedPrograms);
        }
    }

    [Test]
    public void AsyncThread_SurvivesMalformedPackets()
    {
        this.pythonInterface = new PythonInterface();
        using (UdpClient python = PythonInterfaceTests.CreatePython())
        {
            LogAssert.Expect(LogType.Error, new Regex("invalid async request"));
            LogAssert.Expect(LogType.Error, new Regex("invalid async request"));
            CollectionAssert.AreEqual(new byte[] { headerError, 0 }, this.Request(python, new byte[] { }));
            CollectionAssert.AreEqual(new byte[] { headerError, 0 }, this.Request(python, new byte[] { 250 }));

            byte[] reply = this.Request(python, new byte[] { headerConnect, protocolVersion });
            CollectionAssert.AreEqual(new byte[] { headerConnect, 0 }, reply);
        }
    }

    [Test]
    public void PythonExit_FreesCar()
    {
        this.pythonInterface = new PythonInterface();
        using (UdpClient python = PythonInterfaceTests.CreatePython())
        {
            this.Request(python, new byte[] { headerConnect, protocolVersion });
            python.Send(new byte[] { headerPythonExit }, 1, new IPEndPoint(IPAddress.Loopback, asyncPort));

            Stopwatch timer = Stopwatch.StartNew();
            while (this.pythonInterface.ConnectedPrograms.Length > 0 && timer.ElapsedMilliseconds < 2000)
            {
                this.pythonInterface.ProcessPendingRequests();
            }
            Assert.IsEmpty(this.pythonInterface.ConnectedPrograms);
        }
    }

    [Test]
    public void PythonExit_FromOtherPortKeepsCar()
    {
        this.pythonInterface = new PythonInterface();
        using (UdpClient python = PythonInterfaceTests.CreatePython())
        using (UdpClient other = PythonInterfaceTests.CreatePython())
        {
            this.Request(python, new byte[] { headerConnect, protocolVersion });
            other.Send(new byte[] { headerPythonExit }, 1, new IPEndPoint(IPAddress.Loopback, asyncPort));

            Stopwatch timer = Stopwatch.StartNew();
            while (timer.ElapsedMilliseconds < 1000)
            {
                this.pythonInterface.ProcessPendingRequests();
            }
            CollectionAssert.AreEqual(new[] { true }, this.pythonInterface.ConnectedPrograms);
        }
    }

    [Test]
    public void HandleExit_ReleasesPorts()
    {
        this.pythonInterface = new PythonInterface();
        this.pythonInterface.HandleExit();
        this.pythonInterface = null;

        Assert.DoesNotThrow(() =>
        {
            using (new UdpClient(new IPEndPoint(IPAddress.Any, syncPort)))
            using (new UdpClient(new IPEndPoint(IPAddress.Any, asyncPort)))
            {
            }
        });
    }

    [Test]
    public void Constructor_ReportsPortInUse()
    {
        using (new UdpClient(new IPEndPoint(IPAddress.Any, syncPort)))
        {
            LogAssert.Expect(LogType.Error, new Regex("already in use"));
            this.pythonInterface = new PythonInterface();
            StringAssert.Contains("already in use", this.pythonInterface.StartupError);
            Assert.IsEmpty(this.pythonInterface.ConnectedPrograms);
            Assert.DoesNotThrow(() => this.pythonInterface.HandleUpdate());
        }
    }

    [Test]
    public void LargestDatagram_FitsTheSendBufferAndOneUdpDatagram()
    {
        // A color image fragment: 640 x 480 x 4 bytes in 32 packets
        Assert.AreEqual(38400, PythonInterface.LargestDatagramBytes);
        Assert.Greater(PythonInterface.LargestDatagramBytes, 9216, "larger than the macOS default send buffer");
        Assert.GreaterOrEqual(PythonInterface.SendBufferBytes, PythonInterface.LargestDatagramBytes);
        Assert.LessOrEqual(PythonInterface.LargestDatagramBytes, 65507, "UDP payload limit");
    }

    [Test]
    public void LargestDatagram_ArrivesWholeOverLoopback()
    {
        using UdpClient receiver = PythonInterfaceTests.CreatePython();
        using UdpClient sender = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        sender.Client.SendBufferSize = PythonInterface.SendBufferBytes;
        byte[] data = new byte[PythonInterface.LargestDatagramBytes];
        data[data.Length - 1] = 42;

        sender.Send(data, data.Length, (IPEndPoint)receiver.Client.LocalEndPoint);
        IPEndPoint from = null;
        byte[] received = receiver.Receive(ref from);

        Assert.AreEqual(data.Length, received.Length);
        Assert.AreEqual(42, received[received.Length - 1]);
    }

    private static UdpClient CreatePython()
    {
        UdpClient client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        client.Client.ReceiveTimeout = 2000;
        return client;
    }

    /// <summary>
    /// Sends connect requests back to back, then waits until the async thread has queued them, so
    /// the next ProcessPendingRequests drains them together, as in one long frame.
    /// </summary>
    private static void SendConnects(UdpClient python, int version, int count)
    {
        for (int i = 0; i < count; i++)
        {
            python.Send(new byte[] { headerConnect, (byte)version }, 2, new IPEndPoint(IPAddress.Loopback, asyncPort));
        }
        System.Threading.Thread.Sleep(300);
    }

    /// <summary>
    /// Every packet that reaches the program within half a second.
    /// </summary>
    private static byte[][] Replies(UdpClient python)
    {
        System.Collections.Generic.List<byte[]> replies = new System.Collections.Generic.List<byte[]>();
        Stopwatch timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 500)
        {
            if (python.Available > 0)
            {
                IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                replies.Add(python.Receive(ref from));
            }
        }
        return replies.ToArray();
    }

    /// <summary>
    /// Waits until a repeated connect counts as a new request rather than a resend.
    /// </summary>
    private static void WaitPastConnectWindow()
    {
        System.Threading.Thread.Sleep(1100);
    }

    /// <summary>
    /// Sends a packet to the async port and pumps ProcessPendingRequests until a reply arrives.
    /// </summary>
    private byte[] Request(UdpClient python, byte[] packet)
    {
        python.Send(packet, packet.Length, new IPEndPoint(IPAddress.Loopback, asyncPort));

        Stopwatch timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 2000)
        {
            this.pythonInterface.ProcessPendingRequests();
            if (python.Available > 0)
            {
                IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                return python.Receive(ref from);
            }
        }
        throw new TimeoutException("No reply from PythonInterface within 2 s.");
    }
}
