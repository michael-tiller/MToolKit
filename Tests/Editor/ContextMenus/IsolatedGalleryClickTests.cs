using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace MToolKit.Tests.Editor.ContextMenuIsolation
{
  /// <summary>Runs the sample's real PlayMode case after the shared isolated PlayerPrefs preflight.</summary>
  public sealed class IsolatedGalleryClickTests
  {
    private object galleryFixture;
    private Type galleryType;

    [UnityTest]
    public IEnumerator ContextualPointerSubmitUsesRealGalleryWithoutDuplicateClicks()
      => RunGalleryCase("Contextual_pointer_submit_does_not_duplicate_native_button_release_or_replace_a_child");

    [UnityTest]
    public IEnumerator SavedGalleryUsesSharedNativeBoundaryAndFocusInstaller()
      => RunGalleryCase("Saved_gallery_uses_shared_native_boundary_and_focus_installer");

    private IEnumerator RunGalleryCase(string caseName)
    {
      // Reflection keeps test-only assemblies independent; the original sample's
      // setup, actual test coroutine and teardown execute unchanged.
      MenuIsolatedSceneFixture.Prepare();
      yield return new EnterPlayMode();
      galleryType = Type.GetType("MToolKit.ContextMenus.Samples.Tests.MenuGalleryPlayModeTests, MToolKit.ContextMenus.Samples.Tests.PlayMode", true);
      galleryFixture = Activator.CreateInstance(galleryType);
      yield return (IEnumerator)galleryType.GetMethod("LoadSavedGallery").Invoke(galleryFixture, null);
      var test = galleryType.GetMethod(caseName);
      Assert.That(test, Is.Not.Null);
      yield return (IEnumerator)test.Invoke(galleryFixture, null);
    }

    [UnityTearDown]
    public IEnumerator RestoreOwnedStateAndScenes()
    {
      Exception failure = null;
      if (galleryFixture != null)
      {
        var cleanup = (IEnumerator)galleryType.GetMethod("RestoreOwnedState").Invoke(galleryFixture, null);
        while (true)
        {
          bool next;
          try { next = cleanup.MoveNext(); }
          catch (Exception exception) { failure = exception; break; }
          if (!next) break;
          yield return cleanup.Current;
        }
        galleryFixture = null; galleryType = null;
      }
      // Unity's test runner requires ExitPlayMode at the outermost coroutine level.
      var restore = MenuIsolatedSceneFixture.Restore();
      while (restore.MoveNext()) yield return restore.Current;
      if (failure != null) throw failure;
    }
  }
}
