#if RENDER_TRACKER_TEST
// Only Unity/GPU and Native boundaries are replaced; the tracker, clock and
// all three TextureManager implementations are compiled from production source.
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    [Flags]
    public enum HideFlags { None = 0, HideInHierarchy = 1, DontSave = 52 }
    public enum TextureFormat { RGBA32, R8 }
    public enum TextureWrapMode { Clamp }
    public enum ColorSpace { Linear }

    public class Object
    {
        public HideFlags hideFlags;
        public static void DontDestroyOnLoad(Object value) { }
        public static void Destroy(Object value) { }
    }

    public class GameObject : Object
    {
        public bool activeInHierarchy = true;
        public static int SceneSearches;
        public static T[] FindObjectsOfType<T>()
        {
            SceneSearches++;
            throw new InvalidOperationException("Tracker must not search the Unity scene.");
        }
    }

    public class MonoBehaviour : Object
    {
        public GameObject gameObject = new GameObject();
        public bool enabled = true;
    }

    public class Texture2D : Object
    {
        public TextureWrapMode wrapMode;
        public Texture2D(int width, int height, TextureFormat format, bool mipmap) { }
        public void Apply() { }
        public void Reinitialize(int width, int height) { }
        public void Resize(int width, int height) { }
        public void LoadRawTextureData(IntPtr data, int length) { }
    }
}

namespace Agora.Rtc
{
    public enum VIDEO_SOURCE_TYPE { VIDEO_SOURCE_CAMERA_PRIMARY, VIDEO_SOURCE_REMOTE }
    public enum VIDEO_OBSERVER_FRAME_TYPE { FRAME_TYPE_RGBA, FRAME_TYPE_YUV420 }
    public enum IRIS_VIDEO_PROCESS_ERR { ERR_NO_CACHE, ERR_RESIZED }
    public enum CLIENT_ROLE_TYPE { }
    public enum AUDIENCE_LATENCY_LEVEL_TYPE { }
    public enum VIDEO_STREAM_TYPE { }
    public enum CHANNEL_PROFILE_TYPE { }
    public enum THREAD_PRIORITY_TYPE { }
    public class RtcConnection { public uint localUid; public string channelId; }
    public struct IrisColorSpace
    {
        public UnityEngine.ColorSpace ToColorSpace() { return UnityEngine.ColorSpace.Linear; }
    }
    public struct IrisCVideoFrame
    {
        public int type, yStride, uStride, vStride, width, height;
        public IntPtr yBuffer, uBuffer, vBuffer, alphaBuffer;
        public IrisColorSpace colorSpace;
    }
    public interface IVideoStreamManager : IDisposable
    {
        void EnableVideoFrameBuffer(VIDEO_SOURCE_TYPE source, uint uid, string channel, VIDEO_OBSERVER_FRAME_TYPE frame);
        void DisableVideoFrameBuffer(VIDEO_SOURCE_TYPE source, uint uid, string channel, VIDEO_OBSERVER_FRAME_TYPE frame);
        IRIS_VIDEO_PROCESS_ERR GetVideoFrame(ref IrisCVideoFrame data, ref bool fresh,
            VIDEO_SOURCE_TYPE source, uint uid, string channel, VIDEO_OBSERVER_FRAME_TYPE frame);
    }
    public class RtcEngineImpl
    {
        public static RtcEngineImpl Get() { return null; }
        public IVideoStreamManager GetVideoStreamManager() { return null; }
    }
    public class RtcEngine
    {
        public static RtcEngine Current = new RtcEngine();
        public readonly List<TrackData> Reports = new List<TrackData>();
        public readonly List<string> Keys = new List<string>();
        public static RtcEngine Get() { return Current; }
        public int SetParameters(string key, TrackData data)
        {
            Keys.Add(key);
            Reports.Add(data);
            return 0;
        }
    }
    public static class AgoraLog
    {
        public static void Log(string value) { }
        public static void LogWarning(string value) { }
        public static void LogError(string value) { }
    }
    public static class AgoraJson
    {
        public static void WriteEnum(LitJson.JsonWriter writer, VIDEO_SOURCE_TYPE value)
        {
            writer.Write((int)value);
        }
    }
}
#endif
