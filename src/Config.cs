using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace SamsungTvRemote
{
    public class SavedTv
    {
        public string Name { get; set; }
        public string Ip { get; set; }
        public string Mac { get; set; }
        public string Model { get; set; }
        public int Port { get; set; }
        public string AuthToken { get; set; }

        public SavedTv()
        {
            Name = "";
            Ip = "";
            Mac = "";
            Model = "";
            Port = 0; // 0 = auto (try 8002 WSS, fallback 8001 WS)
            AuthToken = "";
        }
    }

    public class PinnedApp
    {
        public string Name { get; set; }
        public string AppId { get; set; }
        public int AppType { get; set; }

        public PinnedApp()
        {
            Name = "";
            AppId = "";
            AppType = 2;
        }
    }

    public class AppConfig
    {
        public string TvIp { get; set; }
        public string TvName { get; set; }
        public string TvMac { get; set; }
        public string TvModel { get; set; }
        public int Port { get; set; }
        public string AuthToken { get; set; }
        public string ClientName { get; set; }
        public bool PinOnTop { get; set; }
        public bool StartWithWindows { get; set; }
        public bool HasShownWelcome { get; set; }
        public bool HasCompletedOnboarding { get; set; }
        public string ThemeName { get; set; }
        public int ScalePercent { get; set; }
        public List<SavedTv> SavedTvs { get; set; }
        public List<PinnedApp> PinnedApps { get; set; }

        public AppConfig()
        {
            TvIp = "";
            TvName = "Samsung TV";
            TvMac = "";
            TvModel = "";
            Port = 0; // 0 = Auto (8002 WSS -> 8001 WS), 8002 = WSS only, 8001 = WS only
            AuthToken = "";
            ClientName = "SamsungPCRemote";
            PinOnTop = false;
            StartWithWindows = false;
            HasShownWelcome = false;
            HasCompletedOnboarding = false;
            ThemeName = "Obsidian";
            ScalePercent = 100;
            SavedTvs = new List<SavedTv>();
            PinnedApps = GetDefaultPinnedApps();
        }

        public static List<PinnedApp> GetDefaultPinnedApps()
        {
            return new List<PinnedApp>
            {
                new PinnedApp { Name = "YouTube", AppId = "111299001912", AppType = 2 },
                new PinnedApp { Name = "Netflix", AppId = "3201907018807", AppType = 2 },
                new PinnedApp { Name = "Prime", AppId = "3201910019365", AppType = 2 },
                new PinnedApp { Name = "Browser", AppId = "org.tizen.browser", AppType = 4 }
            };
        }

        public static string ConfigDir
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(appData, "SamsungTvRemote");
            }
        }

        public static string ConfigPath
        {
            get { return Path.Combine(ConfigDir, "config.json"); }
        }

        public static AppConfig Load()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    string json = File.ReadAllText(ConfigPath);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    AppConfig cfg = ser.Deserialize<AppConfig>(json);
                    if (cfg != null)
                    {
                        if (cfg.SavedTvs == null) cfg.SavedTvs = new List<SavedTv>();
                        if (string.IsNullOrWhiteSpace(cfg.ClientName) || cfg.ClientName == "Samsung PC Remote") cfg.ClientName = "SamsungPCRemote";
                        if (cfg.TvIp == null) cfg.TvIp = "";
                        if (cfg.TvName == null) cfg.TvName = "Samsung TV";
                        if (cfg.TvMac == null) cfg.TvMac = "";
                        if (cfg.TvModel == null) cfg.TvModel = "";
                        if (string.IsNullOrWhiteSpace(cfg.AuthToken)) cfg.AuthToken = "";
                        if (string.IsNullOrWhiteSpace(cfg.ThemeName)) cfg.ThemeName = "Obsidian";
                        if (cfg.ScalePercent < 75 || cfg.ScalePercent > 150) cfg.ScalePercent = 100;
                        if (cfg.PinnedApps == null) cfg.PinnedApps = GetDefaultPinnedApps();
                        return cfg;
                    }
                }
            }
            catch
            {
                // Ignore corrupt config and start fresh
            }
            return new AppConfig();
        }

        public void Save()
        {
            try
            {
                if (!Directory.Exists(ConfigDir))
                {
                    Directory.CreateDirectory(ConfigDir);
                }
                UpsertCurrentTv();
                JavaScriptSerializer ser = new JavaScriptSerializer();
                string json = ser.Serialize(this);
                File.WriteAllText(ConfigPath, json);
            }
            catch
            {
                // Non-fatal
            }
        }

        public void UpsertCurrentTv()
        {
            if (string.IsNullOrWhiteSpace(TvIp)) return;
            if (SavedTvs == null) SavedTvs = new List<SavedTv>();

            SavedTv existing = null;
            foreach (SavedTv tv in SavedTvs)
            {
                if (string.Equals(tv.Ip, TvIp.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    existing = tv;
                    break;
                }
            }

            if (existing == null)
            {
                existing = new SavedTv();
                existing.Ip = TvIp.Trim();
                SavedTvs.Add(existing);
            }

            existing.Name = string.IsNullOrWhiteSpace(TvName) ? "Samsung TV" : TvName.Trim();
            existing.Mac = TvMac ?? "";
            existing.Model = TvModel ?? "";
            existing.Port = Port;
            existing.AuthToken = AuthToken ?? "";
        }

        public static string GetTokenForIp(AppConfig cfg, string ip)
        {
            if (cfg == null || cfg.SavedTvs == null || string.IsNullOrWhiteSpace(ip)) return "";
            if (string.Equals(cfg.TvIp, ip.Trim(), StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(cfg.AuthToken))
            {
                return cfg.AuthToken;
            }
            foreach (SavedTv tv in cfg.SavedTvs)
            {
                if (string.Equals(tv.Ip, ip.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return tv.AuthToken ?? "";
                }
            }
            return "";
        }

        private const string RunRegKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string AppRegName = "SamsungTvRemote";

        public static bool IsAutoStartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegKey, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppRegName);
                    return val != null && !string.IsNullOrWhiteSpace(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool SetAutoStart(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegKey, true))
                {
                    if (key == null) return false;
                    if (enabled)
                    {
                        string exePath = Assembly.GetExecutingAssembly().Location;
                        key.SetValue(AppRegName, "\"" + exePath + "\" --minimized");
                    }
                    else
                    {
                        key.DeleteValue(AppRegName, false);
                    }
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
