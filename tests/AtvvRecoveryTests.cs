using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;

class AtvvRecoveryTests {
    static int failures;
    static Type remote;
    static readonly BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;

    static void Equal<T>(T expected, T actual, string name) {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) {
            Console.WriteLine("FAIL " + name + ": expected=" + expected + " actual=" + actual);
            failures++;
        }
    }

    static object Call(string method, params object[] args) {
        return remote.GetMethod(method, PrivateStatic).Invoke(null, args);
    }

    static object Field(string name) {
        return remote.GetField(name, PrivateStatic).GetValue(null);
    }

    static int PendingKeys() {
        var queue = Field("keyQueue");
        return (int)queue.GetType().GetProperty("Count").GetValue(queue, null);
    }

    static int TakeKey() {
        var queue = Field("keyQueue");
        var action = queue.GetType().GetMethod("Take", Type.EmptyTypes).Invoke(queue, null);
        return (int)action.GetType().GetField("Kind").GetValue(action);
    }

    static void Control(params byte[] data) {
        Call("HandleControl", data, new TaskCompletionSource<bool>());
    }

    static void Main(string[] args) {
        var state = new AtvvConnectionState();
        int initial = state.Generation;
        Equal(false, state.IsReady, "startup needs setup");
        Equal(true, state.TryMarkReady(initial), "initial setup completes");
        Equal(true, state.IsReady, "setup ready");
        int disconnected = state.Invalidate();
        Equal(false, state.IsReady, "single disconnect requires recovery");
        Equal(false, state.TryMarkReady(initial), "stale setup cannot restore readiness");
        Equal(false, state.IsCurrent(initial), "old callbacks are stale");
        Equal(true, state.TryMarkReady(disconnected), "new setup can complete");
        int retry = state.Invalidate();
        state.Invalidate();
        Equal(false, state.TryMarkReady(retry), "disconnect during retry invalidates handshake");

        remote = Assembly.LoadFrom(args[0]).GetType("RemoteMic", true);
        remote.GetField("hotkeyEnabled", PrivateStatic).SetValue(null, true);
        remote.GetField("dumpEnabled", PrivateStatic).SetValue(null, false);
        Equal(0, PendingKeys(), "no key injection worker started by tests");

        Control(0x04, 0x03, 0x00, 0x2A);
        Equal(1, PendingKeys(), "voice press queues one hold");
        Control(0x04, 0x03, 0x00, 0x2A);
        Equal(1, PendingKeys(), "duplicate start does not duplicate hold");
        Call("RequestBleRecovery", "test disconnect while talking");
        Equal(2, PendingKeys(), "disconnect queues release after hold");
        Equal(1, TakeKey(), "hold queued first");
        Equal(2, TakeKey(), "release queued next to restore microphone");
        Equal("Idle", Field("state").ToString(), "disconnect stops audio");
        Equal((byte)0, (byte)Field("sessionId"), "old session id cleared");
        Equal(0, ((List<byte>)Field("audioPending")).Count, "fragments cleared");
        Call("RequestBleRecovery", "test repeated disconnect");
        Equal(0, PendingKeys(), "idle disconnect does not duplicate release");

        var caps = new TaskCompletionSource<bool>();
        var connection = Field("bleState");
        int generation = (int)connection.GetType().GetProperty("Generation").GetValue(connection, null);
        var oldCtl = (Delegate)Call("MakeCtlHandler", generation, caps);
        var oldAudio = (Delegate)Call("MakeAudioHandler", generation);
        Call("RequestBleRecovery", "test old notifications");
        oldCtl.DynamicInvoke(null, null);
        oldAudio.DynamicInvoke(null, null);
        Equal(false, caps.Task.IsCompleted, "old callback cannot acknowledge new connection");
        Equal(0, PendingKeys(), "stale callbacks ignored before accessing event data");

        Control(0x04, 0x03, 0x00, 0x01);
        Control(0x00, 0x02);
        Equal(1, TakeKey(), "normal stop follows hold");
        Equal(2, TakeKey(), "normal stop releases hotkey");
        Control(0x00, 0x02);
        Equal(0, PendingKeys(), "duplicate stop does not duplicate release");

        Control(0x04, 0x03, 0x00, 0x01);
        Control(0x00, 0x00);
        Equal(1, TakeKey(), "MIC_CLOSED follows hold");
        Equal(2, TakeKey(), "MIC_CLOSED releases hotkey and restores microphone");
        Equal(false, (bool)connection.GetType().GetProperty("IsReady").GetValue(connection, null), "MIC_CLOSED requests recovery");

        var check = remote.GetMethod("CheckGatt", PrivateStatic);
        var statusType = check.GetParameters()[0].ParameterType;
        foreach (var value in Enum.GetValues(statusType)) {
            bool threw = false;
            try { check.Invoke(null, new object[] { value, "test GATT operation" }); }
            catch (TargetInvocationException ex) {
                threw = ex.InnerException is InvalidOperationException;
            }
            Equal(value.ToString() != "Success", threw, "GATT status " + value + " is checked");
        }

        Call("HandleControl", new byte[] { 0x0B, 0x01, 0x00, 0x02, 0x00, 0x00, 0x78 }, caps);
        Equal(true, caps.Task.IsCompleted, "CAPS notification acknowledges working subscription");
        Equal(0, PendingKeys(), "tests leave no queued keys");
        Console.WriteLine(failures == 0 ? "PASS ATVV recovery tests" : "FAILURES: " + failures);
        Environment.ExitCode = failures == 0 ? 0 : 1;
    }
}
