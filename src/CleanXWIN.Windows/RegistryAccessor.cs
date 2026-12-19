namespace CleanXWIN.Windows;

using System.Runtime.Versioning;
using CleanXWIN.Domain.Abstractions;
using Microsoft.Win32;

/// <summary>Registry access with explicit hive/view mapping and protected-key enforcement.</summary>
[SupportedOSPlatform("windows")]
public sealed class RegistryAccessor : IRegistryAccessor
{
    private static readonly string[] ProtectedSubKeyTokens =
    {
        @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon",
        @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options",
        @"SOFTWARE\Microsoft\Windows Defender",
        @"SOFTWARE\Policies\Microsoft\Windows Defender",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication",
        @"SYSTEM\CurrentControlSet\Control\Lsa",
        @"SYSTEM\CurrentControlSet\Services",
        @"SYSTEM\CurrentControlSet\Control\Session Manager",
    };

    /// <inheritdoc />
    public IReadOnlyList<RegistryKeyRef> GetSubKeys(RegistryHiveKind hive, string subKeyPath)
    {
        var results = new List<RegistryKeyRef>();
        try
        {
            using var baseKey = OpenBaseKey(hive);
            using var key = baseKey.OpenSubKey(subKeyPath);
            if (key is null)
            {
                return results;
            }

            foreach (var name in key.GetSubKeyNames())
            {
                results.Add(new RegistryKeyRef
                {
                    Name = name,
                    FullPath = subKeyPath + "\\" + name,
                    Hive = hive,
                });
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Unreadable keys are reported as an empty list; callers treat that as "unknown".
        }

        return results;
    }

    /// <inheritdoc />
    public IReadOnlyList<RegistryValueRef> GetValues(RegistryHiveKind hive, string subKeyPath)
    {
        var results = new List<RegistryValueRef>();
        try
        {
            using var baseKey = OpenBaseKey(hive);
            using var key = baseKey.OpenSubKey(subKeyPath);
            if (key is null)
            {
                return results;
            }

            foreach (var name in key.GetValueNames())
            {
                object? value;
                RegistryValueKind kind;
                try
                {
                    value = key.GetValue(name);
                    kind = key.GetValueKind(name);
                }
                catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
                {
                    continue;
                }

                results.Add(new RegistryValueRef
                {
                    Name = name,
                    Value = value?.ToString(),
                    ValueKind = kind.ToString(),
                    KeyPath = subKeyPath,
                    Hive = hive,
                });
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Ignored.
        }

        return results;
    }

    /// <inheritdoc />
    public RegistryValueRef? GetValue(RegistryHiveKind hive, string subKeyPath, string valueName)
    {
        try
        {
            using var baseKey = OpenBaseKey(hive);
            using var key = baseKey.OpenSubKey(subKeyPath);
            if (key is null)
            {
                return null;
            }

            var value = key.GetValue(valueName);
            if (value is null)
            {
                return null;
            }

            return new RegistryValueRef
            {
                Name = valueName,
                Value = value.ToString(),
                ValueKind = key.GetValueKind(valueName).ToString(),
                KeyPath = subKeyPath,
                Hive = hive,
            };
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public bool KeyExists(RegistryHiveKind hive, string subKeyPath)
    {
        try
        {
            using var baseKey = OpenBaseKey(hive);
            using var key = baseKey.OpenSubKey(subKeyPath);
            return key is not null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public bool TryDeleteValue(RegistryHiveKind hive, string subKeyPath, string valueName, out string? error)
    {
        if (IsProtected(subKeyPath))
        {
            error = "The key is on the protected registry list.";
            return false;
        }

        try
        {
            using var baseKey = OpenBaseKey(hive);
            using var key = baseKey.OpenSubKey(subKeyPath, writable: true);
            if (key is null)
            {
                error = "Key not found.";
                return false;
            }

            key.DeleteValue(valueName, throwOnMissingValue: false);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <inheritdoc />
    public bool TrySetValue(RegistryHiveKind hive, string subKeyPath, string valueName, string value, out string? error)
    {
        if (IsProtected(subKeyPath))
        {
            error = "The key is on the protected registry list.";
            return false;
        }

        try
        {
            using var baseKey = OpenBaseKey(hive);
            using var key = baseKey.CreateSubKey(subKeyPath, writable: true);
            if (key is null)
            {
                error = "Key could not be opened for writing.";
                return false;
            }

            key.SetValue(valueName, value, RegistryValueKind.String);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <inheritdoc />
    public RegistryKeyRef? CreateSubKey(RegistryHiveKind hive, string subKeyPath, out string? error)
    {
        if (IsProtected(subKeyPath))
        {
            error = "The key is on the protected registry list.";
            return null;
        }

        try
        {
            using var baseKey = OpenBaseKey(hive);
            using var key = baseKey.CreateSubKey(subKeyPath, writable: true);
            if (key is null)
            {
                error = "Key could not be created.";
                return null;
            }

            error = null;
            return new RegistryKeyRef { Name = subKeyPath, FullPath = subKeyPath, Hive = hive };
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>True when a sub-key path is on the never-modify list.</summary>
    public static bool IsProtected(string subKeyPath)
    {
        if (string.IsNullOrWhiteSpace(subKeyPath))
        {
            return true;
        }

        foreach (var token in ProtectedSubKeyTokens)
        {
            if (subKeyPath.StartsWith(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static RegistryKey OpenBaseKey(RegistryHiveKind hive) => hive switch
    {
        RegistryHiveKind.CurrentUser => RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default),
        RegistryHiveKind.LocalMachine => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64),
        RegistryHiveKind.LocalMachine32 => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32),
        RegistryHiveKind.Users => RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Default),
        _ => RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default),
    };
}
