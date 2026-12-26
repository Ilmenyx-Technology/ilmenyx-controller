// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace Ilmenyx.Platform.Windows;

/// <summary>Missing: the account is not in the group. SignOut: it is, and Windows only honours that after signing out and in. Refused: signed in with it and Windows still said no.</summary>
public enum FpsPermission { Missing, SignOut, Ready, Refused }
public enum FpsPermissionChange { Done, Cancelled, Failed }

/// <summary>What the page shows. <see cref="Member"/>: the account is in the group, so there is something to undo.</summary>
public sealed record FpsPermissionInfo(FpsPermission State, bool Member, string Group);

/// <summary>
/// The Windows permission to hear performance events: being in the built-in group S-1-5-32-559 ("Performance Log Users", translated by Windows).
/// Joining or leaving it runs one fixed command as administrator, only after the user confirms; the user answers Windows' own prompt.
/// </summary>
public sealed partial class WindowsFpsPermission
{
    public const string GroupSid = "S-1-5-32-559";

    /// <summary>What Windows says; replaceable for fixtures.</summary>
    public Func<uint> Probe { get; init; } = WindowsFps.Probe;
    public Func<string> UserSid { get; init; } = () => OperatingSystem.IsWindows() ? WindowsIdentity.GetCurrent().User?.Value ?? "" : "";
    public Func<bool> InToken { get; init; } = () => OperatingSystem.IsWindows() && WindowsIdentity.GetCurrent().Groups?.Contains(new SecurityIdentifier(GroupSid)) == true;
    /// <summary>Whether the account is listed in the group; null when Windows does not say.</summary>
    public Func<string, string, bool?> IsMember { get; init; } = Listed;
    public Func<string> GroupName { get; init; } = NameOfGroup;
    public Func<ProcessStartInfo, int> Run { get; init; } = RunAndWait;

    /// <summary>Slow parts are Windows calls: call it off the interface thread.</summary>
    public FpsPermissionInfo Read()
    {
        string group = GroupName(); bool token = InToken(), member = IsMember(group, UserSid()) ?? token;
        // Starting a session is the only proof; the lists only explain a refusal.
        return new(Probe() == 0 ? FpsPermission.Ready : token ? FpsPermission.Refused : member ? FpsPermission.SignOut : FpsPermission.Missing, member, group);
    }

    /// <summary>Puts the account that runs Ilmenyx in the group or takes it out. Another administrator may answer the prompt: the account stays the one of the SID.</summary>
    public FpsPermissionChange Change(bool join)
    {
        string sid = UserSid();
        if (Command(join, sid) is not { } command) return FpsPermissionChange.Failed;
        int code;
        try { code = Run(command); }
        catch (Win32Exception e) { return e.NativeErrorCode == 1223 /* ERROR_CANCELLED: "No" in the prompt */ ? FpsPermissionChange.Cancelled : FpsPermissionChange.Failed; }
        // The list is what counts: "already a member" is an error for the command and fine for the user.
        return (IsMember(GroupName(), sid) is { } listed ? listed == join : code == 0) ? FpsPermissionChange.Done : FpsPermissionChange.Failed;
    }

    /// <summary>
    /// The fixed command; null unless the account's SID looks like one. The module is loaded by its full path: an elevated PowerShell would
    /// otherwise look for it first in a folder any program of the user can write to.
    /// </summary>
    public static ProcessStartInfo? Command(bool join, string userSid)
    {
        if (!AccountSid().IsMatch(userSid)) return null;
        string home = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0"), verb = join ? "Add" : "Remove";
        string script = $"$ErrorActionPreference='Stop';try{{Import-Module '{Path.Combine(home, "Modules", "Microsoft.PowerShell.LocalAccounts").Replace("'", "''")}';"
            + $"Microsoft.PowerShell.LocalAccounts\\{verb}-LocalGroupMember -SID {GroupSid} -Member {userSid};exit 0}}catch{{exit 1}}";
        return new ProcessStartInfo(Path.Combine(home, "powershell.exe"), $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"{script}\"")
        { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Environment.SystemDirectory };
    }

    // Local, domain and Microsoft accounts are S-1-5-21-…; Entra ID (work or school) accounts are S-1-12-1-….
    [GeneratedRegex(@"\AS-1-(5-21|12-1)(-[0-9]{1,10}){4}\z")] private static partial Regex AccountSid();

    private static int RunAndWait(ProcessStartInfo command)
    {
        using var p = Process.Start(command);
        if (p is null || !p.WaitForExit(60_000)) return -1;
        return p.ExitCode;
    }

    private static string NameOfGroup()
    {
        if (!OperatingSystem.IsWindows()) return "";
        try { string full = new SecurityIdentifier(GroupSid).Translate(typeof(NTAccount)).Value; return full[(full.LastIndexOf('\\') + 1)..]; }
        catch (IdentityNotMappedException) { return ""; }
    }

    private static bool? Listed(string group, string sid)
    {
        if (!OperatingSystem.IsWindows() || group.Length == 0 || NetLocalGroupGetMembers(null, group, 0, out nint list, uint.MaxValue, out int count, out _, 0) != 0) return null;
        try
        {
            for (int i = 0; i < count; i++) // LOCALGROUP_MEMBERS_INFO_0: one SID pointer each
                if (new SecurityIdentifier(Marshal.ReadIntPtr(list, i * nint.Size)).Value == sid) return true;
            return false;
        }
        finally { NetApiBufferFree(list); }
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetLocalGroupGetMembers(string? server, string group, int level, out nint list, uint preferred, out int read, out int total, nint resume);
    [DllImport("netapi32.dll")] private static extern int NetApiBufferFree(nint buffer);
}
