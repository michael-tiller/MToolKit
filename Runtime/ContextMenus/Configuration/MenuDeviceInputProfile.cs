using System;
using MToolKit.Runtime.Input.Contexts;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MToolKit.ContextMenus.Configuration
{
  public enum MenuConfirmationPolicy
  {
    Legacy = 0,
    Explicit = 1,
    ReleaseToConfirm = 2
  }

  /// <summary>Optional input configuration for an opening device on the running platform.</summary>
  [CreateAssetMenu(menuName = "MToolKit/Context Menus/Device Input Profile", fileName = "MenuDeviceInputProfile")]
  public sealed class MenuDeviceInputProfile : ScriptableObject
  {
    [field: SerializeField, Tooltip("An empty list matches any Unity runtime platform.")]
    public RuntimePlatform[] Platforms { get; set; } = Array.Empty<RuntimePlatform>();

    [field: SerializeField, Tooltip("A Unity Input System device layout such as Gamepad or DualShockGamepad. Derived layouts match. An empty value matches any device.")]
    public string DeviceLayout { get; set; }

    [field: SerializeField, Tooltip("Optional role bindings. An empty slot inherits the menu profile's contextual bindings.")]
    public InputContextProfile InputProfile { get; set; }

    [field: SerializeField, Tooltip("Explicit confirmation dismisses an unconfirmed held menu on release. Release To Confirm commits an eligible leaf on release.")]
    public MenuConfirmationPolicy Confirmation { get; set; }

    internal bool Matches(RuntimePlatform platform, InputDevice device)
    {
      if (Platforms != null && Platforms.Length > 0 && Array.IndexOf(Platforms, platform) < 0) return false;
      if (string.IsNullOrEmpty(DeviceLayout)) return true;
      return device != null && (string.Equals(device.layout, DeviceLayout, StringComparison.OrdinalIgnoreCase)
        || InputSystem.IsFirstLayoutBasedOnSecond(device.layout, DeviceLayout));
    }
  }
}
