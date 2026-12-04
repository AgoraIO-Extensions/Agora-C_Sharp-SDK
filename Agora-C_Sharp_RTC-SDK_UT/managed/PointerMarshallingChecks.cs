using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Agora.Rtc;
using Agora.Rtc.LitJson;

// Exercises production JSON, API and callback paths with live addressable memory.
internal static class PointerMarshallingChecks
{
    private static readonly Assembly Sdk = typeof(IRtcEngine).Assembly;
    private const BindingFlags Flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly byte[] Bytes = { 7, 19, 31 };
    private static int checks;
    private static void Check(bool condition, string message)
    { if (!condition) throw new Exception(message); checks++; }
    private static ulong Bits(IntPtr value) => IntPtr.Size == 4 ? unchecked((uint)value.ToInt32()) : unchecked((ulong)value.ToInt64());
    private static void Invoke(string bridge, string method, params object[] args) =>
        Sdk.GetType("Agora.Rtc." + bridge, true).GetMethod(method, Flags).Invoke(null, args);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void PointerSetter(IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate ulong PointerGetter();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ModeSetter(int value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Counter();
    private static T Export<T>(IntPtr shim, string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(shim, name));
    public sealed class PointerValue { public IntPtr buffer; }

    internal static void Run(RtcEngineImpl engine, IntPtr shim)
    {
        CheckJsonPointers();
        using var memory = new AddressableBuffer();
        ulong bits = Bits(memory.Pointer);
        if (IntPtr.Size == 4)
        {
            Check(OperatingSystem.IsWindows(), "32-bit high-address test requires Windows");
            byte[] image = File.ReadAllBytes(Environment.ProcessPath);
            int pe = BitConverter.ToInt32(image, 0x3c);
            Check((BitConverter.ToUInt16(image, pe + 22) & 0x20) != 0, "test executable must enable LARGEADDRESSAWARE");
            Check(bits >= 0x80000000, "test allocation must be above 2 GiB");
        }
        Marshal.Copy(Bytes, 0, memory.Pointer, Bytes.Length);
        CheckCanvases(engine, shim, memory.Pointer);
        var setPointer = Export<PointerSetter>(shim, "TestSetPointer");
        var mode = Export<ModeSetter>(shim, "TestScreenMode");
        var releases = Export<Counter>(shim, "TestScreenReleases");
        var lastPointer = Export<PointerGetter>(shim, "TestLastPointer");
        setPointer(memory.Pointer);
        try
        {
            int before = releases();
            var sources = engine.GetScreenCaptureSources(new SIZE(), new SIZE(), true);
            Check(sources.Length == 1 && sources[0].thumbImage.buffer.SequenceEqual(Bytes), "screen thumbnail high-address copy");
            Check(releases() == before + 1 && lastPointer() == bits, "screen source pointer/release");
            mode(1);
            bool rejected = false;
            try { engine.GetScreenCaptureSources(new SIZE(), new SIZE(), true); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected && releases() == before + 2 && lastPointer() == bits, "screen sources leaked after parsing failure");
            mode(2);
            Check(engine.GetScreenCaptureSources(new SIZE(), new SIZE(), true).Length == 0 && releases() == before + 2, "failed screen request released an unowned resource");
        }
        finally { mode(0); setPointer(IntPtr.Zero); }
        CheckCallbacks(memory.Pointer);
        Console.WriteLine($"PASS: {checks} pointer marshalling checks ({IntPtr.Size * 8}-bit, address 0x{bits:X})");
    }

    private static void CheckJsonPointers()
    {
        ulong[] values = IntPtr.Size == 4
            ? new ulong[] { 0, 1, 0x7fffffff, 0x80000000, 2401221512, 0xffffffff }
            : new ulong[] { 0, 0x80000000, 0xffffffff, 0x100000000, 0x123456789abcdef0, 0x8000000000000000, ulong.MaxValue };
        foreach (ulong value in values)
        {
            string json = "{\"buffer\":" + value.ToString(CultureInfo.InvariantCulture) + "}";
            var decoded = JsonMapper.ToObject<PointerValue>(json);
            Check(Bits(decoded.buffer) == value, "JSON pointer import " + value);
            Check(JsonMapper.ToObject(JsonMapper.ToJson(decoded))["buffer"].ToString() == value.ToString(CultureInfo.InvariantCulture), "JSON pointer export " + value);
        }
        var negative = JsonMapper.ToObject<PointerValue>("{\"buffer\":-1}");
        Check(Bits(negative.buffer) == (IntPtr.Size == 4 ? uint.MaxValue : ulong.MaxValue), "signed JSON pointer import");
        if (IntPtr.Size == 4)
        {
            var extended = JsonMapper.ToObject<PointerValue>("{\"buffer\":18446744071815805832}"); // sign extension of 0x8F1FBB88
            Check(Bits(extended.buffer) == 2401221512, "legacy sign-extended JSON pointer");
            foreach (string value in new[] { "4294967296", "18446744071562067967", "-2147483649" })
            {
                bool rejected = false;
                try { JsonMapper.ToObject<PointerValue>("{\"buffer\":" + value + "}"); }
                catch (OverflowException) { rejected = true; }
                Check(rejected, "out-of-width JSON pointer was truncated: " + value);
            }
        }
    }

    private static void CheckCanvases(RtcEngineImpl engine, IntPtr shim, IntPtr pointer)
    {
        var last = Export<PointerGetter>(shim, "TestLastPointer");
        foreach (ulong value in new[] { Bits(pointer), unchecked((ulong)pointer.ToInt64()) })
        {
            var canvas = new VideoCanvas { view = value };
            Check(engine.SetupLocalVideo(canvas) == 0 && last() == Bits(pointer), "local canvas pointer");
            Check(engine.SetupRemoteVideo(canvas) == 0 && last() == Bits(pointer), "remote canvas pointer");
            Check(engine.SetupRemoteVideoEx(canvas, new RtcConnection("test", 1)) == 0 && last() == Bits(pointer), "remote Ex canvas pointer");
        }
    }

    private static void CheckCallbacks(IntPtr pointer)
    {
        ulong bits = Bits(pointer);
        var rtc = new RtcObserver(); var audio = new AudioObserver(pointer); var video = new VideoObserver(pointer);
        var source = new PlayerObserver(); var reader = new Reader(pointer);
        Invoke("RtcEngineEventHandlerNative", "SetEventHandler", rtc);
        Invoke("AudioEncodedFrameObserverNative", "SetAudioEncodedFrameObserver", audio);
        Invoke("VideoEncodedFrameObserverNative", "SetVideoEncodedFrameObserver", video);
        Invoke("MediaPlayerSourceObserverNative", "AddSourceObserver", 11, source);
        Invoke("MediaPlayerCustomDataProviderNative", "AddCustomDataProvider", 12, reader);
        try
        {
            Send("RtcEngineEventHandlerNative", "IRTCENGINEEVENTHANDLER_ONSTREAMMESSAGE_99898cb", new { connection = new { channelId = "test", localUid = 1 }, remoteUid = 2, streamId = 3, data = bits, length = 3, sentTs = 0 });
            Check(rtc.Calls == 1 && rtc.Data.SequenceEqual(Bytes), "stream message high-address callback");
            Send("RtcEngineEventHandlerNative", "IRTCENGINEEVENTHANDLER_ONAUDIOMETADATARECEIVED_0d4eb96", new { connection = new { channelId = "test", localUid = 1 }, uid = 2, metadata = bits, length = 3 });
            Check(rtc.Calls == 2 && rtc.Data.SequenceEqual(Bytes), "audio metadata high-address callback");
            foreach (string name in new[] { "ONRECORDAUDIOENCODEDFRAME", "ONPLAYBACKAUDIOENCODEDFRAME", "ONMIXEDAUDIOENCODEDFRAME" })
                Send("AudioEncodedFrameObserverNative", "IAUDIOENCODEDFRAMEOBSERVER_" + name + "_d930ddc", new { frameBuffer = bits, length = 3, audioEncodedFrameInfo = new { } });
            Check(audio.Calls == 3, "encoded audio high-address callbacks");
            string result = Send("VideoEncodedFrameObserverNative", "IVIDEOENCODEDFRAMEOBSERVER_ONENCODEDVIDEOFRAMERECEIVED_6922697", new { uid = 2, imageBuffer = bits, length = 3, videoEncodedFrameInfo = new { } });
            Check(video.Calls == 1 && (bool)JsonMapper.ToObject(result)["result"], "encoded video high-address callback");
            Send("MediaPlayerSourceObserverNative", "IMEDIAPLAYERSOURCEOBSERVER_ONMETADATA_469a01b", new { playerId = 11, data = bits, length = 3 });
            Check(source.Calls == 1 && source.Data.SequenceEqual(Bytes), "player metadata high-address callback");
            result = Send("MediaPlayerCustomDataProviderNative", "IMEDIAPLAYERCUSTOMDATAPROVIDER_ONREADDATA_6e75338", new { playerId = 12, buffer = bits, bufferSize = 3 });
            var actual = new byte[3]; Marshal.Copy(pointer, actual, 0, actual.Length);
            Check(reader.Calls == 1 && (int)JsonMapper.ToObject(result)["result"] == 3 && actual.SequenceEqual(new byte[] { 2, 4, 6 }), "custom read high-address writeback");
        }
        finally
        {
            Invoke("RtcEngineEventHandlerNative", "SetEventHandler", new object[] { null });
            Invoke("AudioEncodedFrameObserverNative", "SetAudioEncodedFrameObserver", new object[] { null });
            Invoke("VideoEncodedFrameObserverNative", "SetVideoEncodedFrameObserver", new object[] { null });
            Invoke("MediaPlayerSourceObserverNative", "RemoveSourceObserver", 11);
            Invoke("MediaPlayerCustomDataProviderNative", "RemoveCustomDataProvider", 12);
        }
    }

    private sealed class RtcObserver : IRtcEngineEventHandler
    {
        internal int Calls; internal byte[] Data;
        public override void OnStreamMessage(RtcConnection c, uint uid, int id, byte[] data, ulong length, ulong ts) { Data = data; Calls++; }
        public override void OnAudioMetadataReceived(RtcConnection c, uint uid, byte[] data, ulong length) { Data = data; Calls++; }
    }
    private sealed class PlayerObserver : IMediaPlayerSourceObserver
    { internal int Calls; internal byte[] Data; public override void OnMetaData(byte[] data, int length) { Data = data; Calls++; } }
    private static void CheckBuffer(IntPtr actual, IntPtr expected, int length)
    {
        Check(actual == expected && length == Bytes.Length, "callback pointer/length changed");
        var copy = new byte[length]; Marshal.Copy(actual, copy, 0, length);
        Check(copy.SequenceEqual(Bytes), "callback high-address memory contents");
    }
    private sealed class AudioObserver : IAudioEncodedFrameObserver
    {
        private readonly IntPtr pointer; internal int Calls; internal AudioObserver(IntPtr p) { pointer = p; }
        private void Read(IntPtr p, int n) { CheckBuffer(p, pointer, n); Calls++; }
        public override void OnRecordAudioEncodedFrame(IntPtr p, int n, EncodedAudioFrameInfo info) => Read(p, n);
        public override void OnPlaybackAudioEncodedFrame(IntPtr p, int n, EncodedAudioFrameInfo info) => Read(p, n);
        public override void OnMixedAudioEncodedFrame(IntPtr p, int n, EncodedAudioFrameInfo info) => Read(p, n);
    }
    private sealed class VideoObserver : IVideoEncodedFrameObserver
    { private readonly IntPtr pointer; internal int Calls; internal VideoObserver(IntPtr p) { pointer = p; } public override bool OnEncodedVideoFrameReceived(uint uid, IntPtr p, ulong n, EncodedVideoFrameInfo info) { CheckBuffer(p, pointer, checked((int)n)); Calls++; return true; } }
    private sealed class Reader : IMediaPlayerCustomDataProvider
    { private readonly IntPtr pointer; internal int Calls; internal Reader(IntPtr p) { pointer = p; } public override int OnReadData(IntPtr p, int n) { Check(p == pointer && n == 3, "custom read pointer changed"); Marshal.Copy(new byte[] { 2, 4, 6 }, 0, p, 3); Calls++; return 3; } }

    [StructLayout(LayoutKind.Sequential)] private struct Header
    { internal IntPtr Name, Data; internal uint Size; internal IntPtr Result, Buffer, Length; internal uint Count; }
    private static string Send(string bridge, string constant, object value)
    {
        string name = (string)Sdk.GetType("Agora.Rtc.AgoraApiType", true).GetField(constant, Flags).GetRawConstantValue();
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value));
        IntPtr eventName = Marshal.StringToHGlobalAnsi(name), data = Marshal.AllocHGlobal(bytes.Length + 1);
        IntPtr result = Marshal.AllocHGlobal(1024), header = Marshal.AllocHGlobal(Marshal.SizeOf<Header>());
        try
        {
            Marshal.Copy(bytes, 0, data, bytes.Length); Marshal.WriteByte(data, bytes.Length, 0);
            Marshal.Copy(new byte[1024], 0, result, 1024);
            Marshal.StructureToPtr(new Header { Name = eventName, Data = data, Size = (uint)bytes.Length, Result = result }, header, false);
            Invoke(bridge, "OnEvent", header);
            return Marshal.PtrToStringAnsi(result);
        }
        finally { Marshal.FreeHGlobal(header); Marshal.FreeHGlobal(result); Marshal.FreeHGlobal(data); Marshal.FreeHGlobal(eventName); }
    }

    private sealed class AddressableBuffer : IDisposable
    {
        internal readonly IntPtr Pointer;
        private readonly bool virtualMemory;
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint allocationType, uint protect);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool VirtualFree(IntPtr address, UIntPtr size, uint freeType);
        internal AddressableBuffer()
        {
            virtualMemory = OperatingSystem.IsWindows() && IntPtr.Size == 4;
            if (virtualMemory)
            {
                for (uint address = 0x90000000; address < 0xf0000000; address += 0x01000000)
                {
                    Pointer = VirtualAlloc(new IntPtr(unchecked((int)address)), new UIntPtr(65536), 0x3000, 0x04);
                    if (Pointer != IntPtr.Zero) break;
                }
                if (Pointer == IntPtr.Zero) throw new Exception("Could not allocate live high-address memory: " + Marshal.GetLastWin32Error());
            }
            else Pointer = Marshal.AllocHGlobal(65536);
        }
        public void Dispose()
        {
            if (virtualMemory) Check(VirtualFree(Pointer, UIntPtr.Zero, 0x8000), "high-address allocation was not released");
            else Marshal.FreeHGlobal(Pointer);
        }
    }
}
