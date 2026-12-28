using System.Security.AccessControl;
using System.Security.Principal;

namespace Prosvet.Core;

/// <summary>
/// Creates the data folder so that only administrators can write to it. The app runs elevated and starts
/// programs from this folder, so a folder that an ordinary process can change would hand out admin rights.
/// </summary>
public static class SecureDirectory
{
    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier System_ = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);

    public static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public static void Ensure(string path)
    {
        if (!IsElevated)
        {
            // Development runs only: the release manifest requires administrator rights.
            Directory.CreateDirectory(path);
            return;
        }

        var dir = new DirectoryInfo(path);
        if (dir.Exists && !IsTrusted(dir))
        {
            // Somebody without admin rights made this folder first. Nothing in it can be trusted.
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) dir.Delete();
            else dir.Delete(recursive: true);
            dir.Refresh();
        }

        if (!dir.Exists) dir.Create(BuildSecurity());
        else dir.SetAccessControl(BuildSecurity());
    }

    private static bool IsTrusted(DirectoryInfo dir)
    {
        if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        var owner = dir.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
        return Admins.Equals(owner) || System_.Equals(owner);
    }

    private static DirectorySecurity BuildSecurity()
    {
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(Admins);
        security.AddAccessRule(new(Admins, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new(System_, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new(Users, FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
        return security;
    }
}
