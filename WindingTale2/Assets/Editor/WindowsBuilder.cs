using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Produces the Windows (Win64) release build that is uploaded to Steam.
/// Batch mode: Unity.exe -batchmode -quit -executeMethod WindowsBuilder.BuildWindows [-buildOutput dir]
/// </summary>
public static class WindowsBuilder
{
    // Fixed ASCII name: the exe name also names the _Data folder and the Steam launch
    // option, where spaces and non-ASCII characters are an avoidable risk.
    private const string ExeName = "WindingTale.exe";

    private const string IconPath = "Assets/Editor/AppIcon.png";

    [UnityEditor.MenuItem("Build/Build Windows (1280x720 Windowed)")]
    public static void BuildWindows()
    {
        string outputDir;
        if (Application.isBatchMode)
        {
            // No UI available in batch mode: -buildOutput, or the git-ignored default folder.
            outputDir = GetArgument("-buildOutput") ?? "Builds/Windows";
        }
        else
        {
            outputDir = EditorUtility.SaveFolderPanel("Choose Windows Build Folder", "", "");
            if (string.IsNullOrEmpty(outputDir))
            {
                Debug.Log("[WindowsBuilder] Build cancelled by user.");
                return;
            }
        }

        ApplyReleaseSettings();

        BuildPlayerOptions options = new BuildPlayerOptions
        {
            scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
            locationPathName = Path.Combine(outputDir, ExeName),
            target = BuildTarget.StandaloneWindows64,
            targetGroup = BuildTargetGroup.Standalone,
            // Never a development build. LZ4HC-compressed data files: textures and meshes
            // ship uncompressed otherwise.
            options = BuildOptions.CompressWithLz4HC
        };

        BuildSummary summary = BuildPipeline.BuildPlayer(options).summary;
        bool succeeded = summary.result == BuildResult.Succeeded;

        // All localized text lives in Addressables; without them the game runs with no text.
        string catalogDir = Path.Combine(outputDir, "WindingTale_Data/StreamingAssets/aa");
        if (succeeded && !Directory.Exists(catalogDir))
        {
            Debug.LogError("[WindowsBuilder] Localization bundles are missing: " + catalogDir);
            succeeded = false;
        }

        if (succeeded)
        {
            Debug.Log($"[WindowsBuilder] Build succeeded: {summary.totalSize} bytes at {summary.outputPath}");
        }
        else
        {
            Debug.LogError($"[WindowsBuilder] Build failed: {summary.result}, {summary.totalErrors} errors");
        }

        if (Application.isBatchMode) EditorApplication.Exit(succeeded ? 0 : 1);
    }

    private static void ApplyReleaseSettings()
    {
        // Windowed mode, 1280x720, not full screen.
        PlayerSettings.defaultScreenWidth = 1280;
        PlayerSettings.defaultScreenHeight = 720;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultIsNativeResolution = false;
        PlayerSettings.resizableWindow = false;

        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, "com.ToneyGames.WindingTale");

        // Do not depend on this machine's Addressables preference.
        AddressableAssetSettingsDefaultObject.Settings.BuildAddressablesWithPlayerBuild =
            AddressableAssetSettings.PlayerBuildOption.BuildWithPlayer;

        ApplyIcon();
    }

    private static void ApplyIcon()
    {
        // .meta files are git-ignored, so the import settings are set here as well.
        TextureImporter importer = AssetImporter.GetAtPath(IconPath) as TextureImporter;
        if (importer == null)
        {
            Debug.LogWarning("[WindowsBuilder] No icon at " + IconPath + ", the exe keeps the Unity icon.");
            return;
        }
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.alphaIsTransparency = true;
        importer.SaveAndReimport();

        Texture2D icon = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
        int count = PlayerSettings.GetIconSizes(NamedBuildTarget.Standalone, IconKind.Application).Length;
        PlayerSettings.SetIcons(NamedBuildTarget.Standalone,
            Enumerable.Repeat(icon, count).ToArray(), IconKind.Application);
    }

    private static string GetArgument(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
