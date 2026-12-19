using System.Diagnostics.CodeAnalysis;

namespace CmdManager.Core;

/// <summary>Rules for workspace names shown in the client (e.g. "Work", "Personal").</summary>
public static class WorkspaceName
{
    public const int MaxLength = 64;
    public const string DefaultName = "Default";

    public static bool TryValidate(string? name, [NotNullWhen(false)] out string? error)
    {
        error = null;
        name = name?.Trim();
        if (string.IsNullOrEmpty(name))
            error = "Workspace name is required.";
        else if (name.Length > MaxLength)
            error = $"Workspace name is longer than {MaxLength} characters.";
        else if (name.Any(char.IsControl))
            error = "Workspace name may not contain control characters.";
        else if (name is "." or "..")
            error = "Workspace name is not valid.";
        return error is null;
    }

    public static string Normalize(string name) => name.Trim().ToUpperInvariant();

    public static string Parse(string name)
    {
        if (!TryValidate(name, out var error))
            throw new ArgumentException(error, nameof(name));
        return name.Trim();
    }
}
