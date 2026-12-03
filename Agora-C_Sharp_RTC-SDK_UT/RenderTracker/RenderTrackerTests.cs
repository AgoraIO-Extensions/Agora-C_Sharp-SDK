#if RENDER_TRACKER_TEST
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Agora.Rtc;
using UnityEngine;

class RenderTrackerTests
{
    static readonly List<TextureManager> Managers = new List<TextureManager>();
    static readonly RtcConnection Connection = new RtcConnection { channelId = "room", localUid = 7 };

    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static void Invoke(object target, string method)
    {
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, null);
    }

    static T Create<T>(uint uid, string channel, long frameInterval) where T : TextureManager, new()
    {
        var manager = new T();
        Managers.Add(manager);
        Invoke(manager, "Awake");
        manager.SetVideoStreamIdentity(uid, channel,
            channel == "" ? VIDEO_SOURCE_TYPE.VIDEO_SOURCE_CAMERA_PRIMARY : VIDEO_SOURCE_TYPE.VIDEO_SOURCE_REMOTE);
        manager.renderTrackClock.Add(frameInterval);
        return manager;
    }

    static AgoraRenderTrackerMgr Tracker()
    {
        var tracker = new AgoraRenderTrackerMgr();
        AgoraRenderTrackerMgr.Instance = tracker;
        Invoke(tracker, "Awake");
        tracker.AddRtcConnection(Connection);
        tracker.AddRemoteUid(Connection, 101);
        tracker.AddRemoteUid(Connection, 102);
        return tracker;
    }

    static void Tick(AgoraRenderTrackerMgr tracker)
    {
        typeof(AgoraRenderTrackerMgr).GetField("_lastTrackTimestampMs", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(tracker, 0L);
        Invoke(tracker, "Update");
        Check(GameObject.SceneSearches == 0, "A telemetry tick searched the scene.");
    }

    static void Destroy(TextureManager manager)
    {
        Invoke(manager, "OnDestroy");
        Managers.Remove(manager);
    }

    static void Counter(MetricCounters metrics, int id, int value)
    {
        Check(metrics.counters.Single(c => c.counterId == id).value == value, "Counter changed: " + id);
    }

    static void EmptyEngineDoesNotScan()
    {
        var tracker = Tracker();
        tracker.RemoveRtcConnection(Connection);
        Tick(tracker);
        Check(RtcEngine.Current.Reports.Count == 0, "Empty engine reported counters.");
    }

    static void ReportsRgbaYuvAndYuva()
    {
        // Managers may predate the engine/tracker.
        Create<TextureManager>(42, "", 20);
        Create<TextureManagerYUV>(101, "room", 40);
        Create<TextureManagerYUVA>(102, "room", 50);
        var tracker = Tracker();
        Tick(tracker);
        Check(RtcEngine.Current.Keys.Count == 3 && RtcEngine.Current.Keys.All(k => k == "rtc.report.argus_counters"), "Report key changed.");
        var reports = RtcEngine.Current.Reports;
        Check(reports.All(r => r.data.Count == 1), "Per-stream reporting changed.");
        var localReport = reports.Single(r => r.data.Single().uid == 0);
        Check(!localReport.connection.HasValue() && localReport.videoSourceType.GetValue() == VIDEO_SOURCE_TYPE.VIDEO_SOURCE_CAMERA_PRIMARY,
            "Local stream attribution changed.");
        var remoteReports = reports.Where(r => r.data.Single().uid != 0);
        Check(remoteReports.All(r => r.connection.GetValue() == Connection && !r.videoSourceType.HasValue()), "Remote attribution changed.");
        var data = reports.SelectMany(r => r.data).ToArray();
        var local = localReport.data.Single();
        Counter(local, 526, 50);
        Counter(local, 577, 20);
        Counter(data.Single(m => m.uid == 101), 537, 25);
        Counter(data.Single(m => m.uid == 101), 576, 40);
        Counter(data.Single(m => m.uid == 102), 537, 20);
        Counter(data.Single(m => m.uid == 102), 576, 50);
        Invoke(tracker, "Update");
        Check(RtcEngine.Current.Reports.Count == 3, "Six-second throttle was lost.");
    }

    static void FiltersInactiveAndDontSave()
    {
        var manager = Create<TextureManager>(101, "room", 40);
        var tracker = Tracker();
        manager.gameObject.activeInHierarchy = false;
        Tick(tracker);
        Check(RtcEngine.Current.Reports.Count == 0, "Inactive object was reported.");
        manager.gameObject.activeInHierarchy = true;
        manager.hideFlags = HideFlags.DontSave;
        Tick(tracker);
        Check(RtcEngine.Current.Reports.Count == 0, "DontSave object was reported.");
        manager.hideFlags = HideFlags.None;
        manager.enabled = false; // FindObjectsOfType includes disabled components on active GameObjects.
        Tick(tracker);
        Check(RtcEngine.Current.Reports.Single().data.Single().uid == 101, "Disabled component was lost.");
    }

    static void DestroyedManagersAreRemoved()
    {
        var manager = Create<TextureManagerYUVA>(101, "room", 40);
        var tracker = Tracker();
        Tick(tracker);
        RtcEngine.Current.Reports.Clear();
        Destroy(manager);
        Tick(tracker);
        Check(RtcEngine.Current.Reports.Count == 0, "Destroyed manager remained registered.");
        Create<TextureManagerYUVA>(101, "room", 40);
        Tick(tracker);
        Check(RtcEngine.Current.Reports.Single().data.Count == 1, "Recreated manager was duplicated or lost.");
    }

    static void TrackerRecreationKeepsLiveManagers()
    {
        Create<TextureManagerYUV>(101, "room", 40);
        Tick(Tracker());
        AgoraRenderTrackerMgr.Instance = null;
        RtcEngine.Current = new RtcEngine();
        Tick(Tracker());
        Check(RtcEngine.Current.Reports.Single().data.Single().uid == 101, "Tracker recreation lost live managers.");
    }

    static void FiltersOtherChannelsAndEmptyClocks()
    {
        Create<TextureManager>(101, "another-room", 40);
        var empty = Create<TextureManager>(102, "room", 40);
        typeof(TextureManager).GetField("_renderTrackClock", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(empty, new RenderTrackClock(60));
        Tick(Tracker());
        Check(RtcEngine.Current.Reports.Count == 0, "Invalid or unrelated data was reported.");
    }

    static int Main()
    {
        var tests = new Action[] { EmptyEngineDoesNotScan, ReportsRgbaYuvAndYuva,
            FiltersInactiveAndDontSave, DestroyedManagersAreRemoved,
            TrackerRecreationKeepsLiveManagers, FiltersOtherChannelsAndEmptyClocks };
        int failures = 0;
        foreach (var test in tests)
        {
            RtcEngine.Current = new RtcEngine();
            GameObject.SceneSearches = 0;
            try { test(); Console.WriteLine("PASS " + test.Method.Name); }
            catch (Exception error) { failures++; Console.WriteLine("FAIL " + test.Method.Name + ": " + error.GetBaseException().Message); }
            finally
            {
                foreach (var manager in Managers.ToArray()) Destroy(manager);
                AgoraRenderTrackerMgr.Instance = null;
            }
        }
        return failures == 0 ? 0 : 1;
    }
}
#endif
