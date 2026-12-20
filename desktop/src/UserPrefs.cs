using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace AiUiTuner
{
    internal sealed class RecentTarget
    {
        public string Title { get; set; }
        public string Kind { get; set; } // folder | file | url | image | demo
        public string Target { get; set; }
        public string LastOpened { get; set; }
    }

    internal sealed class UserPrefsData
    {
        public bool ProMode { get; set; }
        public bool OnboardingDismissed { get; set; }
        public List<RecentTarget> Recent { get; set; }

        public UserPrefsData()
        {
            ProMode = false;
            OnboardingDismissed = false;
            Recent = new List<RecentTarget>();
        }
    }

    internal static class UserPrefsStore
    {
        private const int MaxRecentItems = 5;

        public static string ResolvePrefsPath(string baseDirOverride)
        {
            string dir = string.IsNullOrEmpty(baseDirOverride)
                ? MainWindow.ResolveUserDataFolder()
                : baseDirOverride;
            return Path.Combine(dir, "user-prefs.json");
        }

        public static UserPrefsData Load()
        {
            return Load(null);
        }

        public static UserPrefsData Load(string baseDirOverride)
        {
            try
            {
                string path = ResolvePrefsPath(baseDirOverride);
                if (!File.Exists(path)) return new UserPrefsData();
                string json = File.ReadAllText(path, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                UserPrefsData data = ser.Deserialize<UserPrefsData>(json);
                if (data == null) return new UserPrefsData();
                if (data.Recent == null) data.Recent = new List<RecentTarget>();
                if (data.Recent.Count > MaxRecentItems)
                {
                    data.Recent.RemoveRange(MaxRecentItems, data.Recent.Count - MaxRecentItems);
                }
                return data;
            }
            catch
            {
                return new UserPrefsData();
            }
        }

        public static void Save(UserPrefsData data)
        {
            Save(data, null);
        }

        public static void Save(UserPrefsData data, string baseDirOverride)
        {
            if (data == null) return;
            try
            {
                if (data.Recent == null) data.Recent = new List<RecentTarget>();
                string path = ResolvePrefsPath(baseDirOverride);
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                JavaScriptSerializer ser = new JavaScriptSerializer();
                string json = ser.Serialize(data);
                File.WriteAllText(path, json, new UTF8Encoding(false));
            }
            catch
            {
            }
        }

        public static void RecordRecent(UserPrefsData data, string kind, string title, string target)
        {
            if (data == null || string.IsNullOrWhiteSpace(target)) return;
            if (data.Recent == null) data.Recent = new List<RecentTarget>();

            string cleanTarget = target.Trim();
            string cleanTitle = string.IsNullOrWhiteSpace(title) ? cleanTarget : title.Trim();
            string cleanKind = string.IsNullOrWhiteSpace(kind) ? "folder" : kind.Trim();

            for (int i = data.Recent.Count - 1; i >= 0; i--)
            {
                RecentTarget r = data.Recent[i];
                if (r == null || string.Equals(r.Target, cleanTarget, StringComparison.OrdinalIgnoreCase))
                {
                    data.Recent.RemoveAt(i);
                }
            }

            RecentTarget item = new RecentTarget();
            item.Kind = cleanKind;
            item.Title = cleanTitle;
            item.Target = cleanTarget;
            item.LastOpened = DateTime.Now.ToString("MM-dd HH:mm");
            data.Recent.Insert(0, item);

            if (data.Recent.Count > MaxRecentItems)
            {
                data.Recent.RemoveRange(MaxRecentItems, data.Recent.Count - MaxRecentItems);
            }
        }
    }
}
