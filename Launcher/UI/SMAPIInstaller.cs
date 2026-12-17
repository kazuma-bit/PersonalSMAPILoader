using Octokit;
using Launcher.Tool;
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xamarin.Essentials;

namespace Launcher.UI;

internal static class SMAPIInstaller
{
    public const string GitOwner = "NRTnarathip";
    public const string SMAPIGitRepoName = "SMAPI-Android";
    public const string SMAPIGitRepoUrl = $"https://github.com/{GitOwner}/{SMAPIInstaller.SMAPIGitRepoName}";
    public const string LauncherGitRepoName = "SMAPI-Android-Launcher";
    public const string LauncherGithubRepoUrl = $"https://github.com/{GitOwner}/{SMAPIInstaller.LauncherGitRepoName}";
    public const string NexusModsUrl = "https://nexusmods.com/stardewvalley/mods/44436";
    record SmapiMetadata(DateTime LastWriteUtc, long BuildCode, Version Version, string BuildType);
    static readonly object _metadataLock = new();
    static SmapiMetadata _cachedMetadata;

    static SmapiMetadata ReadMetadata()
    {
        if (IsInstalled is false)
            return null;

        var path = GetInstallFilePath;
        var mtime = File.GetLastWriteTimeUtc(path);
        lock (_metadataLock)
        {
            if (_cachedMetadata is not null && _cachedMetadata.LastWriteUtc == mtime)
                return _cachedMetadata;
        }

        long buildCode = 0;
        Version version = new(0, 0, 0, 0);
        string buildType = "Release";
        try
        {
            using var stream = File.OpenRead(path);
            using var assembly = Mono.Cecil.AssemblyDefinition.ReadAssembly(stream);
            var types = assembly.MainModule.Types;

            var androidBuild = types.SingleOrDefault(t => t.FullName == "StardewModdingAPI.Android.AndroidBuildInfo");
            if (androidBuild is not null)
            {
                if (androidBuild.Fields.SingleOrDefault(p => p.Name == "BuildCode")?.Constant is string buildStr
                    && long.TryParse(buildStr, out var parsedCode))
                    buildCode = parsedCode;

                // assemblies built before BuildType existed are unverified test builds
                var typeStr = androidBuild.Fields.SingleOrDefault(p => p.Name == "BuildType")?.Constant as string;
                buildType = typeStr is "Release" ? "Release" : "Debug";
            }

            var constantsType = types.SingleOrDefault(t => t.FullName == "StardewModdingAPI.EarlyConstants");
            if (constantsType?.Fields.SingleOrDefault(p => p.Name == "RawApiVersionForAndroid")?.Constant is string verStr
                && Version.TryParse(verStr, out var parsedVer))
                version = parsedVer;
        }
        catch (Exception ex)
        {
            Console.WriteLine("Read SMAPI metadata failed: " + ex);
        }

        var meta = new SmapiMetadata(mtime, buildCode, version, buildType);
        lock (_metadataLock)
            _cachedMetadata = meta;
        return meta;
    }

    public static void InvalidateCache()
    {
        lock (_metadataLock)
            _cachedMetadata = null;
    }

    public static long GetBuildCode() => ReadMetadata()?.BuildCode ?? 0;

    public static Version GetCurrentVersion() => ReadMetadata()?.Version ?? new Version(0, 0, 0, 0);

    public static string GetBuildType() => ReadMetadata()?.BuildType ?? "Release";

    public static string GetCurrentVersionDisplay()
    {
        var meta = ReadMetadata();
        if (meta is null)
            return "0.0.0.0";
        string version = meta.Version.ToString();
        return meta.BuildType == "Debug" ? $"{version}-Debug" : version;
    }

    public async static Task<Version?> AsyncGetGitLatestVersion()
    {
        try
        {
            var github = new GitHubClient(new ProductHeaderValue("SMAPI-Android-Launcher"));
            var release = await github.Repository.Release.GetLatest(
                SMAPIInstaller.GitOwner, SMAPIInstaller.SMAPIGitRepoName);

            return ParseVersion(release.TagName);
        }
        catch
        {
        }
        return null;
    }

    public static Version ParseVersion(string tag)
    {
        var match = Regex.Match(tag ?? "", @"\d+(?:\.\d+)+");
        return match.Success && Version.TryParse(match.Value, out var version) ? version : null;
    }

    static bool IsSMAPIZipFromPickFile(FileResult pick)
    {
        var fileName = pick.FileName;

        if (fileName.EndsWith(".zip") is false)
            return false;

        if (fileName.Contains("SMAPI") && fileName.Contains("Android"))
        {
            //check file size should less than PC
            //on PC SMAPI-4.1.10-installer-for-developers.zip
            //file size 40mb

            //on Android SMAPI-4.1.10.2-(1735397682).zip
            //file size 1.5mb
            var fileInfo = new FileInfo(pick.FullPath);

            //less than 30mb
            return FileTool.ConvertBytesToMB(fileInfo.Length) <= 10;
        }


        return false;
    }

    public static Action OnInstalledSMAPI;
    public static async void OnClickInstallSMAPIZip(object sender, EventArgs eventArgs)
    {
        try
        {

            var pick = await FilePickerTool.PickZipFile(title: "Please Pick File SMAPI-Android-4.x.x.xxxx.zip Android");
            if (pick == null)
                return;

            //assert SMAPI it's android
            if (IsSMAPIZipFromPickFile(pick) is false)
            {
                DialogTool.Show("SMAPI Installer Error", "Please select file SMAPI-Android-4.x.x.xxxx.zip for Android");
                return;
            }

            await Task.Run(() => InstallSMAPIFromZipFile(pick.FullPath));
            InvalidateCache();
            OnInstalledSMAPI?.Invoke();

        }
        catch (Exception ex)
        {
            ToastNotifyTool.Notify(ex.ToString());
            Console.WriteLine(ex);
        }
    }
    static void InstallSMAPIFromZipFile(string smapiZipFilePath)
    {
        using (var zip = ZipFile.OpenRead(smapiZipFilePath))
        {
            var stardewDir = GameAssemblyManager.AssembliesDirPath;
            foreach (var entry in zip.Entries)
            {
                //folder entry has no file to write and would land as a junk file
                if (FileTool.IsEntryDirectory(entry))
                    continue;

                //remove first dir name if nested (e.g. 'SMAPI-4.1.10.2/Hello.dll' -> 'Hello.dll')
                string normalized = entry.FullName.Replace('\\', '/');
                int slashIndex = normalized.IndexOf('/');
                string newEntryFileName = slashIndex >= 0 ? normalized[(slashIndex + 1)..] : normalized;
                if (string.IsNullOrEmpty(newEntryFileName))
                    continue;

                var destExtractFilePath = FileTool.SafeJoin(stardewDir, newEntryFileName);
                ZipFileTool.Extract(entry, destExtractFilePath);
            }
        }

    }
    public static void UninstallSMAPI()
    {
        if (IsInstalled is false)
            return;
        File.Delete(GetInstallFilePath);
        InvalidateCache();
    }

    public const string StardewModdingAPIFileName = "StardewModdingAPI.dll";
    public static string GetInstallFilePath => Path.Combine(GameAssemblyManager.AssembliesDirPath, StardewModdingAPIFileName);
    public static bool IsInstalled => File.Exists(GetInstallFilePath);
}
