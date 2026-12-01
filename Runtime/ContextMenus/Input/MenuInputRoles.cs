using System;
using MToolKit.Runtime.Input.Contexts;

namespace MToolKit.ContextMenus.Input
{
  /// <summary>Stable wheel group roles for use in contextual input profiles.</summary>
  public static class MenuInputRoles
  {
    public static readonly InputRoleId PreviousWheel = new InputRoleId(new Guid("fde4a87b-a378-4a34-9f40-4f40ada66af1"));
    public static readonly InputRoleId NextWheel = new InputRoleId(new Guid("4546d006-4d07-412b-9024-6e3e2231c709"));
  }
}
