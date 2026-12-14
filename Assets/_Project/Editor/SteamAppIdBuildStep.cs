using System;
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;

namespace TW.EditorTools
{
    /// <summary>
    /// Writes <c>steam_appid.txt</c> (app id 480) next to the built player after every standalone build.
    ///
    /// Steam reads this file from the game's working directory - i.e. beside the executable - during
    /// development to know which app to run as, so SteamAPI_Init succeeds without launching through Steam.
    /// It is easy to forget after wiping the build folder for a clean build; generating it here means a
    /// clean build always has it. 480 is Spacewar, Valve's public test app id.
    ///
    /// NOTE: a shipping Steam build should NOT contain steam_appid.txt - it forces the app id and bypasses
    /// the ownership/DRM check. Delete it (or strip it in the release pipeline) before publishing.
    /// </summary>
    public static class SteamAppIdBuildStep
    {
        private const string AppId = "480";

        [PostProcessBuild(1)]
        public static void OnPostprocessBuild(BuildTarget target, string pathToBuiltProject)
        {
            // Only the standalone targets that ship with Steam. pathToBuiltProject is the executable path,
            // so its directory is the build root where Steam looks for the file.
            if (target != BuildTarget.StandaloneWindows &&
                target != BuildTarget.StandaloneWindows64 &&
                target != BuildTarget.StandaloneLinux64)
                return;

            string buildDir = Path.GetDirectoryName(pathToBuiltProject);
            if (string.IsNullOrEmpty(buildDir)) return;

            string file = Path.Combine(buildDir, "steam_appid.txt");
            try
            {
                // No trailing newline: Steam wants just the number.
                File.WriteAllText(file, AppId);
                Debug.Log($"[Build] Wrote steam_appid.txt ({AppId}) to '{file}'.");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Build] Could not write steam_appid.txt to '{file}': {e.Message}");
            }
        }
    }
}
