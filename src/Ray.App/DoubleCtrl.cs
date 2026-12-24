using System.Runtime.InteropServices;

namespace Ray.App;

// Subscribe only while this gesture is selected. Never suppress input or retain
// the identity of other keys. A non-Ctrl event simply cancels the sequence.
internal sealed class DoubleCtrl
{
    internal const string Gesture = "DoubleCtrl";
    private const uint Interval = 350;
    private uint pressed;
    private uint? released;
    private int held;
    private bool clean;

    [StructLayout(LayoutKind.Sequential)]
    private struct Device
    {
        public ushort Page, Usage;
        public uint Flags;
        public nint Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public uint Type, Size;
        public nint Device, Param;
        public ushort Scan, Flags, Reserved, Key;
        public uint Message, Extra;
    }

    [DllImport("user32")] private static extern bool RegisterRawInputDevices(ref Device device, uint count, uint size);
    [DllImport("user32")] private static extern uint GetRawInputData(nint handle, uint command, out KeyboardInput data, ref uint size, uint headerSize);
    [DllImport("user32")] private static extern uint GetMessageTime();
    [DllImport("user32")] private static extern short GetAsyncKeyState(int key);

    internal bool Register(nint target)
    {
        const uint inputSink = 0x100, remove = 1;
        var keyboard = new Device { Page=1, Usage=6, Flags=target==0 ? remove : inputSink, Target=target };
        if (!RegisterRawInputDevices(ref keyboard, 1, (uint)Marshal.SizeOf<Device>())) return false;
        held=0;
        released=null;
        clean=false;
        return true;
    }

    internal bool Process(nint handle)
    {
        uint expected=(uint)Marshal.SizeOf<KeyboardInput>();
        uint size=expected;
        const uint input=0x10000003;
        if (GetRawInputData(handle,input,out var packet,ref size,(uint)(8+2*IntPtr.Size))!=expected || packet.Type!=1)
            return false;
        int side=packet.Key switch
        {
            0x11 => (packet.Flags & 2)==0 ? 1 : 2,
            0xA2 => 1, 0xA3 => 2,
            _ => 0
        };
        bool other=side!=0 && (Down(0x10) || Down(0x12) || Down(0x5B) || Down(0x5C) || Down(1) || Down(2));
        return Feed(side, (packet.Flags & 1)!=0, GetMessageTime(), other);

        static bool Down(int key) => GetAsyncKeyState(key)<0;
    }

    // Use message timestamps, including across tick-count wrap or a busy UI thread.
    internal bool Feed(int side, bool up, uint time, bool otherHeld=false)
    {
        if (side==0 || otherHeld)
        {
            clean=false;
            released=null;
            if (side==0) return false;
        }
        if (!up)
        {
            clean=held==0 && !otherHeld;
            held|=side;
            pressed=time;
            return false;
        }
        bool tap=clean && held==side && unchecked(time-pressed)<=Interval;
        held &= ~side;
        clean=false;
        bool trigger=tap && released is uint last && unchecked(time-last)<=Interval;
        released=tap && !trigger ? time : null;
        return trigger;
    }
}
