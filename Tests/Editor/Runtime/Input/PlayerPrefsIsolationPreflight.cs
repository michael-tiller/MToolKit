// Scratch draft: promote into the MToolKit editor test assembly only after review.
// This must run in EditMode, immediately before the test enters PlayMode.
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using UnityEditor;
using UnityEngine;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public static class PlayerPrefsIsolationPreflight
  {
    public static void Require()
    {
#if !UNITY_EDITOR_WIN
      throw new InvalidOperationException("This isolation preflight is implemented only for Windows Editor.");
#else
      string company = Required("PR74_ISOLATION_COMPANY");
      string product = Required("PR74_ISOLATION_PRODUCT");
      string canary = Required("PR74_ISOLATION_CANARY");
      string expectedPath = Required("PR74_ISOLATION_PERSISTENT_PATH");
      string evidence = Required("PR74_ISOLATION_PREFLIGHT_EVIDENCE");
      if (!Regex.IsMatch(company, @"\APR74Co_[0-9a-f]{32}\z") ||
          !Regex.IsMatch(product, @"\APR74Product_[0-9a-f]{32}\z") ||
          !Regex.IsMatch(canary, @"\APR74Canary_[0-9a-f]{32}\z"))
        throw new InvalidOperationException("Isolation identity or canary is not an owned random identifier.");
      if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
        throw new InvalidOperationException("PlayerPrefs preflight must precede PlayMode.");
      if (PlayerSettings.companyName != company || PlayerSettings.productName != product ||
          Application.companyName != company || Application.productName != product)
        throw new InvalidOperationException("Editor/application identity differs from the isolated identity.");
      if (!string.Equals(Path.GetFullPath(Application.persistentDataPath).TrimEnd('\\', '/'),
                         Path.GetFullPath(expectedPath).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Unexpected persistent data path.");

      string registryPath = @"Software\Unity\UnityEditor\" + company + @"\" + product;
      // Only the unique key's value *names* are inspected. No registry values are read.
      if (HasCanaryName(registryPath, canary) || PlayerPrefs.HasKey(canary))
        throw new InvalidOperationException("Canary already exists; refusing to overwrite it.");
      bool presentAfterWrite = false;
      try
      {
        PlayerPrefs.SetInt(canary, 1);
        PlayerPrefs.Save();
        presentAfterWrite = HasCanaryName(registryPath, canary);
        if (!presentAfterWrite)
          throw new InvalidOperationException("PlayerPrefs canary did not reach the expected isolated Editor key.");
      }
      finally
      {
        // Delete only the uniquely generated key, never other preferences or the registry tree.
        PlayerPrefs.DeleteKey(canary);
        PlayerPrefs.Save();
      }
      if (PlayerPrefs.HasKey(canary) || HasCanaryName(registryPath, canary))
        throw new InvalidOperationException("The isolated canary was not removed.");
      // Exclusive creation prevents stale evidence from being mistaken for this invocation.
      using (var stream = new FileStream(evidence, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
      using (var writer = new StreamWriter(stream))
      {
        writer.WriteLine("isolated-playerprefs-preflight-passed");
        writer.WriteLine("company=" + company);
        writer.WriteLine("product=" + product);
        writer.WriteLine("canary=" + canary);
        writer.WriteLine("persistentDataPath=" + Application.persistentDataPath);
      }
#endif
    }

    private static string Required(string name)
    {
      string result = Environment.GetEnvironmentVariable(name);
      if (string.IsNullOrWhiteSpace(result))
        throw new InvalidOperationException("Missing isolated test environment: " + name);
      return result;
    }

    private static bool HasCanaryName(string registryPath, string canary)
    {
      using (RegistryKey key = Registry.CurrentUser.OpenSubKey(registryPath, false))
        return key != null && key.GetValueNames().Any(name =>
          name.StartsWith(canary + "_h", StringComparison.Ordinal));
    }
  }
}
