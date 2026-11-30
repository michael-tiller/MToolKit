using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using MToolKit.Runtime.Input.Contexts;
using MToolKit.Runtime.Navigation.Enums;
using MToolKit.Runtime.Navigation.Interfaces;
using MToolKit.Runtime.Navigation.Services;
using MToolKit.Runtime.Navigation.Views;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using VContainer;
using Object = UnityEngine.Object;

namespace MToolKit.Tests.Editor.Runtime.Input
{
  public sealed class NativeFocusNavigationTests
  {
    [UnityTest]
    public IEnumerator PushInstallsFocusBeforeShowAndRetiresWithView()
    {
      var prepare = typeof(InputDirectGestureNativeTests).GetMethod("PrepareEmptyPlayMode", BindingFlags.NonPublic | BindingFlags.Static);
      Assert.That(prepare, Is.Not.Null);
      prepare.Invoke(null, null);
      yield return new EnterPlayMode();
      yield return ExerciseInPlayMode().ToCoroutine();
    }

    private static async UniTask ExerciseInPlayMode()
    {
      var canvas = new GameObject("focus install canvas");
      var prefab = new GameObject("focus install view").AddComponent<NativeFocusNavigationProbeView>();
      prefab.gameObject.SetActive(false);
      var probe = new NativeFocusNavigationProbeInstaller();
      NativeFocusNavigationProbeView.Probe = probe;
      var builder = new ContainerBuilder();
      var canvases = new Dictionary<ECanvasType, Transform> { [ECanvasType.Main] = canvas.transform };
      builder.RegisterInstance(probe).As<INativeFocusViewInstaller>();
      builder.Register<INavigationService>(resolver => new NavigationService(resolver, canvases), Lifetime.Singleton);
      using var container = builder.Build();
      try
      {
        var service = (NavigationService)container.Resolve<INavigationService>();
        var view = await service.PushAsync(ECanvasType.Main, prefab);
        Assert.That(probe.InstallCalls, Is.EqualTo(1), "The actual navigation path must install the new view.");
        Assert.That(view.InstalledBeforeShow, Is.True, "Focus relays must exist before Show can select a field.");
        Assert.That(probe.Disposals, Is.Zero);
        Object.Destroy(view.gameObject);
        await UniTask.Yield();
        Assert.That(probe.Disposals, Is.EqualTo(1), "Destroying the view retires its installation exactly once.");
      }
      finally
      {
        NativeFocusNavigationProbeView.Probe = null;
        if (prefab != null) Object.Destroy(prefab.gameObject);
        if (canvas != null) Object.Destroy(canvas);
      }
    }

    [UnityTearDown]
    public IEnumerator RestoreScenes() => new InputDirectGestureNativeTests().RestoreScenes();
  }

  public sealed class NativeFocusNavigationProbeView : View
  {
    public static NativeFocusNavigationProbeInstaller Probe;
    public bool InstalledBeforeShow { get; private set; }
    public override void Show()
    {
      InstalledBeforeShow = Probe != null && Probe.InstallCalls == 1;
      base.Show();
    }
  }

  public sealed class NativeFocusNavigationProbeInstaller : INativeFocusViewInstaller
  {
    public int InstallCalls { get; private set; }
    public int Disposals { get; private set; }
    public IDisposable Install(Transform root)
    {
      Assert.That(root, Is.Not.Null);
      InstallCalls++;
      return new Scope(this);
    }
    private sealed class Scope : IDisposable
    {
      private NativeFocusNavigationProbeInstaller owner;
      public Scope(NativeFocusNavigationProbeInstaller owner) => this.owner = owner;
      public void Dispose() { if (owner == null) return; owner.Disposals++; owner = null; }
    }
  }
}
