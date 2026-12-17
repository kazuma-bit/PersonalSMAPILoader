using Android.App;
using Newtonsoft.Json.Linq;
using Launcher.Tool;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Launcher.UI;

internal static class ModInstaller
{
    public static string ModsDirPath = Path.Combine(FileTool.ExternalFilesDir, "Mods");

    public static async void OnClickInstallMod(Action OnInstalledCallback = null)
    {
        InstallDebug.Log("install: tap");
        try
        {
            var files = await FilePickerTool.PickZipFiles();
            InstallDebug.Log($"install: picker returned {(files is null ? "null" : files.Count + " file(s)")}");

            if (files is null)
            {
                // null = permission/provider/copy error (ยกเลิกจะได้ list ว่าง)
                InstallDebug.ShowDialog("Install Debug — no file received");
                return;
            }

            if (files.Count == 0)
                return;

            TaskTool.Run(LauncherActivity.Instance, () =>
            {
                InstallModZips(files, OnInstalledCallback);
                return Task.CompletedTask;
            });
        }
        catch (Exception ex)
        {
            InstallDebug.Log("install: failed: " + ex);
            ErrorDialogTool.Show(ex);
        }
    }

    /// <summary>ติดตั้งหลายไฟล์แบบต่อเนื่อง: progress popup + สรุปผลท้ายงาน (ไฟล์เสียไม่หยุดทั้งชุด)</summary>
    static void InstallModZips(List<string> files, Action onInstalledCallback)
    {
        InstallDebug.Log($"install: starting {files.Count} file(s)");
        TaskTool.SetTitle("Installing Mods");
        var results = new List<ModInstallResult>();
        var failures = new List<string>();
        var installedById = BuildInstalledModIndex();

        for (int i = 0; i < files.Count; i++)
        {
            var file = files[i];
            var fileName = Path.GetFileName(file);
            InstallDebug.Log($"install: [{i + 1}/{files.Count}] {fileName}");
            TaskTool.NewLine($"[{i + 1}/{files.Count}] {fileName}");
            TaskTool.SetProgress(i * 100 / files.Count);

            try
            {
                results.Add(InstallModFile(file, installedById));
                InstallDebug.Log($"install: installed {fileName}");
            }
            catch (Exception ex)
            {
                failures.Add($"{fileName}: {ex.Message}");
                InstallDebug.Log($"install: failed {fileName}: {ex.GetType().Name}: {ex.Message}");
                TaskTool.NewLine("Failed: " + ex.Message);
            }
            finally
            {
                // ไฟล์เป็นสำเนาใน cache ที่ picker สร้างไว้ ใช้เสร็จแล้วลบได้
                try
                {
                    File.Delete(file);
                    var parent = Path.GetDirectoryName(file);
                    if (!string.IsNullOrEmpty(parent) && !Directory.EnumerateFileSystemEntries(parent).Any())
                        Directory.Delete(parent);
                }
                catch (Exception) { }
            }
        }

        TaskTool.SetProgress(100);
        TaskTool.NewLine(string.Format("Done: {0} installed, {1} failed",
                results.Count, failures.Count));
        InstallDebug.Log($"install: done, {results.Count} installed, {failures.Count} failed");
        foreach (var failure in failures)
            InstallDebug.Log("install: " + failure);

        // ปิด progress ก่อนแล้วค่อยสรุปผล ไม่ให้ dialog ซ้อนกัน
        TaskTool.CloseBusyDialog();
        TaskTool.RunMainThread(() =>
        {
            var activity = LauncherActivity.Instance ?? ActivityTool.CurrentActivity;
            if (activity is not null && !activity.IsFinishing && !activity.IsDestroyed)
                new ModInstallResultDialog(activity, results, failures).Show();
            onInstalledCallback?.Invoke();
        });
    }

    /// <summary>แตก archive ลง cache ก่อน เพื่อรู้ชื่อโฟลเดอร์จริงและ UniqueID แล้วค่อยวางลง Mods</summary>
    static ModInstallResult InstallModFile(string filePath, Dictionary<string, string> installedById)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext is not (".rar" or ".zip"))
            throw new Exception("Unsupported file type: " + Path.GetExtension(filePath));

        var staging = Path.Combine(Application.Context.CacheDir.AbsolutePath, "mod_install");
        if (Directory.Exists(staging))
            Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);

        try
        {
            // SharpCompress อ่านได้ทั้ง zip และ rar (BCL อ่าน rar ไม่ได้)
            FileTool.ExtractArchiveTo(filePath, staging);

            var manifestFiles = new List<string>();
            ModTool.FindManifestFile(staging, manifestFiles);
            if (manifestFiles.Count == 0)
                throw new Exception("Not found manifest.json");

            // mod pack: หลาย manifest ใน archive เดียวกันนับเป็นหลายม็อด
            var archiveName = Path.GetFileNameWithoutExtension(filePath);
            var result = new ModInstallResult { ZipFileName = Path.GetFileName(filePath) };
            foreach (var manifestFile in manifestFiles)
                result.Mods.Add(InstallStagedMod(manifestFile, staging, archiveName, installedById));

            return result;
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, true);
            }
            catch (Exception) { }
        }
    }

    /// <summary>วางม็อดจาก staging ลง Mods: ถ้ามี UniqueID เดิมอยู่แล้ว (รวมตัวที่ disable ซึ่งมี "." นำหน้า) เขียนทับโฟลเดอร์เดิม</summary>
    static (string Name, string Version) InstallStagedMod(
        string manifestFile, string staging, string archiveName, Dictionary<string, string> installedById)
    {
        var modDir = Path.GetDirectoryName(manifestFile);
        // manifest อยู่รากของ archive: ไม่มีชื่อโฟลเดอร์ ใช้ชื่อ archive แทน
        var folderName = modDir == staging ? archiveName : Path.GetFileName(modDir);

        var manifest = JObject.Parse(File.ReadAllText(manifestFile));
        var uniqueId = manifest["UniqueID"]?.ToString();
        string target = null;
        if (!string.IsNullOrEmpty(uniqueId))
            installedById.TryGetValue(uniqueId, out target);
        target ??= Path.Combine(ModsDirPath, folderName);

        FileTool.CopyDirectory(modDir, target);
        if (!string.IsNullOrEmpty(uniqueId))
            installedById[uniqueId] = target;

        return (
            manifest["Name"]?.ToString() ?? "(unknown)",
            manifest["Version"]?.ToString() ?? "?");
    }

    /// <summary>สร้างดัชนี UniqueID -> folder ของม็อดที่ติดตั้งไว้ทั้งหมดครั้งเดียวต่อรอบการติดตั้ง</summary>
    static Dictionary<string, string> BuildInstalledModIndex()
    {
        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var manifestFiles = new List<string>();
        ModTool.FindManifestFile(ModsDirPath, manifestFiles);
        foreach (var file in manifestFiles)
        {
            var id = ReadUniqueId(file);
            if (!string.IsNullOrEmpty(id) && !index.ContainsKey(id))
                index[id] = Path.GetDirectoryName(file);
        }
        return index;
    }

    static string ReadUniqueId(string manifestFile)
    {
        try
        {
            return JObject.Parse(File.ReadAllText(manifestFile))["UniqueID"]?.ToString();
        }
        catch (Exception)
        {
            return null;
        }
    }
    internal static bool TryDeleteMod(string folderPath, bool cleaupParentFolder = false)
    {
        try
        {
            // check if is root Mods
            if (ModsDirPath == folderPath)
                return false;

            if (Directory.Exists(folderPath) is false)
                return false;

            Directory.Delete(folderPath, true);

            //clean up folder parent if need
            if (cleaupParentFolder)
            {
                var parentDir = Directory.GetParent(folderPath).FullName;
                if (parentDir != ModsDirPath && !Directory.EnumerateFileSystemEntries(parentDir).Any())
                    Directory.Delete(parentDir, true);
            }

            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
            ErrorDialogTool.Show(ex);
            return false;
        }
    }
}
