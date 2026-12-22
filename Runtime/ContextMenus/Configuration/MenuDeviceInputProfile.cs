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
    ReleaseToConfirm = 2,
    /// <summary>Release confirms an aimed root leaf. Branches and deeper actions use explicit confirmation.</summary>
    ReleaseRootLeafToConfirm = 3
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

    [field: SerializeField, Tooltip("Explicit dismisses on release. Release To Confirm commits an eligible leaf at any depth. Release Root Leaf To Confirm commits root leaves on release and leaves branches and submenus open for Submit.")]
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
