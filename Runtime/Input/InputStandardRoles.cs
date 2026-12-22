using System;

namespace MToolKit.Runtime.Input.Contexts
{
  /// <summary>Stable, extensible semantic roles shared by input profile authors.</summary>
  public static class InputStandardRoles
  {
    public static readonly InputRoleId Navigate = new InputRoleId(new Guid("4c0c5f5f-cfd1-4b7d-9bc2-1569b8fe049e"));
    public static readonly InputRoleId Point = new InputRoleId(new Guid("eb32691c-ec36-4fd2-9377-8624854560d9"));
    public static readonly InputRoleId Scroll = new InputRoleId(new Guid("e07aabc0-c06b-46d2-a86e-0fface04f9ae"));
    public static readonly InputRoleId Submit = new InputRoleId(new Guid("bd62c960-8702-47a9-ba49-93da44a6ff04"));
    public static readonly InputRoleId PointerSubmit = new InputRoleId(new Guid("d2766d54-ab22-4a08-aa04-df4221ce2f40"));
    public static readonly InputRoleId Back = new InputRoleId(new Guid("d99e510f-f49e-47b0-a4a4-0e49e1b114df"));
    public static readonly InputRoleId DismissAll = new InputRoleId(new Guid("5313b20b-079c-45d1-898b-083581b4a5c9"));
    public static readonly InputRoleId Previous = new InputRoleId(new Guid("b7189bce-3622-4386-ac3b-be3edad47c86"));
    public static readonly InputRoleId Next = new InputRoleId(new Guid("19636178-8b8d-432c-9d63-fcdc20ee0099"));
    public static readonly InputRoleId PreviousSecondary = new InputRoleId(new Guid("4d23f0cc-8d94-427e-ab12-068f8df87515"));
    public static readonly InputRoleId NextSecondary = new InputRoleId(new Guid("3532202c-1547-43be-8517-ad378396b7ff"));
    public static readonly InputRoleId Auxiliary = new InputRoleId(new Guid("2301b185-a3e4-4ca7-8a23-701436797321"));
    public static readonly InputRoleId Additional = new InputRoleId(new Guid("0fe49890-0082-4fd3-89b5-2c43c6588a11"));
    public static readonly InputRoleId FurtherAuxiliary1 = new InputRoleId(new Guid("f3c4e2b8-0bcb-44fd-9413-d06bb6f0c821"));
    public static readonly InputRoleId FurtherAuxiliary2 = new InputRoleId(new Guid("1cb3af45-c10c-4359-8566-675cf9f95907"));
    public static readonly InputRoleId CategoryPrevious = new InputRoleId(new Guid("dd592606-9740-4c72-bc99-6a90e07ce08b"));
    public static readonly InputRoleId CategoryNext = new InputRoleId(new Guid("db88ade3-4af8-41c5-8daa-aacc6ce2ec36"));
    public static readonly InputRoleId VariantPrevious = new InputRoleId(new Guid("37f1ffa8-cbae-4b5b-b1e0-c2bae95bcfb7"));
    public static readonly InputRoleId VariantNext = new InputRoleId(new Guid("e03ac5f5-bb15-4ff1-b906-3ac5ed0c98f1"));
    public static readonly InputRoleId OpenContext = new InputRoleId(new Guid("97cbdf9e-a1c3-4b21-b380-a3f97502093e"));
  }
}
