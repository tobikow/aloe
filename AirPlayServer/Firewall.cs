using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace AirPlayServer;

internal enum FirewallStatus
{
    // Not checked yet, or the firewall could not be read. No warning is shown.
    Unknown,
    Allowed,
    // Nothing lets this exe in on the connected private or domain network, or
    // a rule blocks it there. AllowProgram fixes both.
    Blocked,
    PublicNetwork,
}

internal enum FirewallChange
{
    Added,
    Declined,
    Failed,
}

// Windows Firewall blocks the receiver's ports unless an inbound rule allows
// this exe. Dismissing Windows' first-run prompt leaves a block rule behind and
// the prompt never returns, so devices see the receiver but cannot connect.
internal static class Firewall
{
    private const int ProfileDomain = 1;
    private const int ProfilePrivate = 2;
    private const int ProfilePublic = 4;
    private const int DirectionInbound = 1;
    private const int ActionBlock = 0;
    private const string RuleName = "aloe";
    private const int ErrorCancelled = 1223;
    private const int TimeoutMs = 30000;

    // The argument that has an elevated copy of this app run ReplaceRules.
    public const string AllowArgument = "--allow-firewall";

    // Reading the rules does not need administrator rights, but it takes a
    // moment; call it off the UI thread.
    public static FirewallStatus Check(string program)
    {
        try
        {
            Type? policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (policyType == null)
            {
                return FirewallStatus.Unknown;
            }
            dynamic policy = Activator.CreateInstance(policyType)!;
            int activeProfiles = policy.CurrentProfileTypes;

            // The profiles on which a rule for this exe allows or blocks it.
            int allowed = 0;
            int blocked = 0;
            foreach (dynamic rule in policy.Rules)
            {
                if (rule.Direction != DirectionInbound || !rule.Enabled ||
                    !IsProgram((string?)rule.ApplicationName, program))
                {
                    continue;
                }
                if (rule.Action == ActionBlock)
                {
                    blocked |= (int)rule.Profiles;
                }
                else
                {
                    allowed |= (int)rule.Profiles;
                }
            }

            // Every connected network has one profile, and devices on it can
            // connect if that profile lets them in. Several can be active at
            // once, so a rule for one of them says nothing about the others.
            bool blockedOnTrusted = false;
            bool anyProfile = false;
            foreach (int profile in new[] { ProfileDomain, ProfilePrivate, ProfilePublic })
            {
                if ((activeProfiles & profile) == 0)
                {
                    continue;
                }
                anyProfile = true;
                bool firewallOn = policy.FirewallEnabled[profile];
                bool blockedHere = (blocked & profile) != 0;
                bool allowedHere = (allowed & profile) != 0 || policy.DefaultInboundAction[profile] != ActionBlock;
                if (!firewallOn || (allowedHere && !blockedHere))
                {
                    return FirewallStatus.Allowed;
                }
                // The rule AllowProgram adds covers private and domain networks.
                blockedOnTrusted |= profile != ProfilePublic;
            }
            return !anyProfile ? FirewallStatus.Unknown
                : blockedOnTrusted ? FirewallStatus.Blocked
                : FirewallStatus.PublicNetwork;
        }
        catch (Exception)
        {
            // The firewall is read through late-bound COM, which fails in many
            // ways. None of them is worth more than not showing a warning.
            return FirewallStatus.Unknown;
        }
    }

    // Allows this exe on private and domain networks and removes the rules that
    // block it. Needs administrator rights, so Windows shows a UAC prompt.
    // Blocks for half a minute at most; call it off the UI thread.
    public static FirewallChange AllowProgram(string program)
    {
        ProcessStartInfo info = new(program, AllowArgument)
        {
            UseShellExecute = true,
            Verb = "runas",
        };
        try
        {
            using Process? process = Process.Start(info);
            if (process == null || !process.WaitForExit(TimeoutMs))
            {
                return FirewallChange.Failed;
            }
            return process.ExitCode == 0 ? FirewallChange.Added : FirewallChange.Failed;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == ErrorCancelled)
        {
            return FirewallChange.Declined;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return FirewallChange.Failed;
        }
    }

    // Runs as administrator in a copy of this app. Block rules win over allow
    // rules, so all inbound rules for this exe make way for a new one. Returns
    // the exit code.
    public static int ReplaceRules(string program)
    {
        // Fails if there are none.
        RunNetsh("delete", "rule", "name=all", "dir=in", $"program={program}");
        return RunNetsh("add", "rule", $"name={RuleName}", "dir=in", "action=allow", $"program={program}",
            "enable=yes", "profile=private,domain");
    }

    private static int RunNetsh(params string[] arguments)
    {
        // Started directly and by its full path, so no command interpreter
        // gets to expand anything in the path of this exe.
        ProcessStartInfo info = new(Path.Combine(Environment.SystemDirectory, "netsh.exe"))
        {
            CreateNoWindow = true,
            WorkingDirectory = Environment.SystemDirectory,
        };
        foreach (string argument in (string[])["advfirewall", "firewall", .. arguments])
        {
            info.ArgumentList.Add(argument);
        }
        using Process? process = Process.Start(info);
        return process != null && process.WaitForExit(TimeoutMs) ? process.ExitCode : 1;
    }

    // Rules made in the Windows Firewall console store paths with environment
    // variables in them.
    private static bool IsProgram(string? ruleProgram, string program)
    {
        return ruleProgram != null && string.Equals(Environment.ExpandEnvironmentVariables(ruleProgram), program,
            StringComparison.OrdinalIgnoreCase);
    }
}
