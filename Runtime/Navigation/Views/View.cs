// Navigation/Views/View.cs

using System;
using MToolKit.Runtime.Navigation.Enums;
using MToolKit.Runtime.Navigation.Interfaces;
using MToolKit.Runtime.Navigation.Services;
using Serilog;
using UnityEngine;
using UnityEngine.UI;
using VContainer;
using ILogger = Serilog.ILogger;
using Logger = Serilog.Core.Logger;

namespace MToolKit.Runtime.Navigation.Views
{
  public abstract class View : MonoBehaviour, IView
  {
    private static readonly Lazy<ILogger> logLazy = new(() => Log.Logger.ForContext<View>().ForFeature("Navigation.Views"));
    private static ILogger log => logLazy.Value ?? Logger.None;
    private NavigationService sceneNavigation;

    public GameObject GameObject => gameObject;

    [field: SerializeField]
    public ECanvasType Canvas { get; private set; } = ECanvasType.None;

    [field: SerializeField]
    public bool SelfDestruct { get; private set; } = true;

    [field: SerializeField]
    public Selectable DefaultNavigationTarget { get; private set; }

    /// <summary>Supplies a contextual fallback, such as a neighboring row after a collection changes.</summary>
    public virtual Selectable FindNavigationRecoveryTarget(GameObject previousSelection) => null;

    /// <summary>Remembers the live selection for this scope before changing its targets, or returns its previous selection.</summary>
    protected GameObject GetNavigationSelection()
      => (sceneNavigation ?? navigationService as NavigationService)?.GetNavigationSelection(this);

    /// <summary>Notifies the owning navigation service after a subview or selectable collection changes.</summary>
    public void NotifyNavigationTargetsChanged()
    {
      if (sceneNavigation != null) sceneNavigation.NotifyNavigationTargetsChanged(this);
      else if (navigationService is NavigationService service)
        service.NotifyNavigationTargetsChanged(this);
    }

    /// <summary>Requests selection when a navigation command opened the view.</summary>
    protected void RequestNavigationFocus()
      => (sceneNavigation ?? navigationService as NavigationService)?.RequestNavigationFocus(this);

    internal void BindSceneNavigation(NavigationService service) => sceneNavigation = service;

    [Inject]
    protected INavigationService navigationService { get; set; }

    /// <summary>Whether this view may execute its screen commands.</summary>
    public bool CanReceiveScreenInput => gameObject.activeInHierarchy &&
      ((sceneNavigation ?? navigationService) is not IScreenInputScope scope || scope.CanReceiveScreenInput(this));

    /// <summary>Notifies screen commands when their routed view is covered or revealed.</summary>
    public event Action<bool> ScreenInputChanged;

    internal void NotifyScreenInputChanged(bool focused) => ScreenInputChanged?.Invoke(focused);

    public virtual void Show()
    {
      log.ForGameObject(gameObject).ForMethod().Verbose("Show() called on {0}, setting active to true", GetType().Name);
      gameObject.SetActive(true);
      log.ForGameObject(gameObject).ForMethod().Verbose("Show() completed on {0}, active state: {1}", GetType().Name, gameObject.activeInHierarchy);
    }

    public virtual void Hide()
    {
      log.ForGameObject(gameObject).ForMethod().Verbose("Hide() called on {0}, active state: {1}", GetType().Name, gameObject.activeInHierarchy);
      if (navigationService != null)
        navigationService.Cleanup(Canvas, this);
      if (gameObject != null) log.ForGameObject(gameObject).ForMethod().Verbose("Hide() completed on {0}, active state: {1}", GetType().Name, gameObject.activeInHierarchy);
    }
  }
}
