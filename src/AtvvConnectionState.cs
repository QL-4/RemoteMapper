sealed class AtvvConnectionState {
    readonly object syncRoot = new object();
    int generation;
    bool ready;

    public object SyncRoot { get { return syncRoot; } }
    public int Generation { get { lock (syncRoot) return generation; } }
    public bool IsReady { get { lock (syncRoot) return ready; } }

    public int Invalidate() {
        lock (syncRoot) {
            ready = false;
            return ++generation;
        }
    }

    public bool IsCurrent(int expectedGeneration) {
        lock (syncRoot) return generation == expectedGeneration;
    }

    public bool TryMarkReady(int expectedGeneration) {
        lock (syncRoot) {
            if (generation != expectedGeneration) return false;
            ready = true;
            return true;
        }
    }
}
