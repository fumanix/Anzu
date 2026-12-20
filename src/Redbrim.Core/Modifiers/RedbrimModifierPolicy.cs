namespace Redbrim.Core.Modifiers;

[Flags]
public enum ModifierKeyMask
{
    None = 0,
    Ctrl = 1 << 0,
    Shift = 1 << 1,
    Alt = 1 << 2
}

public enum ResultKind
{
    Unknown = 0,
    Application,
    File,
    Directory,
    Calculator,
    Command,
    WebSearch,
    Url,
    Action
}

public enum ResolvedActionKind
{
    PrimaryOpen = 0,
    RevealInExplorer,
    CopyPath,
    CopyValue,
    CopyExpression,
    ExecuteCommand,
    SafeRevealRiskyFile
}

public sealed record ModifierTargetDescriptor(
    ResultKind Kind,
    string DefaultSubtitle,
    string? FullPath = null,
    string? CopyText = null,
    string? CalculatorExpression = null,
    string? CalculatorRawValue = null)
{
    public static ModifierTargetDescriptor ForCalculator(
        string expression,
        string rawValue,
        string defaultSubtitle = "按 Enter 复制计算结果") =>
        new(
            Kind: ResultKind.Calculator,
            DefaultSubtitle: defaultSubtitle,
            FullPath: null,
            CopyText: rawValue,
            CalculatorExpression: expression,
            CalculatorRawValue: rawValue);
}

public sealed record ModifierResolution(
    ModifierKeyMask EffectiveModifiers,
    ResolvedActionKind ActionKind,
    string DisplaySubtitle,
    string? BadgeHint,
    string? ActionPayload,
    bool IsRiskyFileGuarded);

/// <summary>
/// Pure, zero-WPF modifier action & safety policy:
/// - Ctrl reveals file/app/dir in Explorer or copies full calculator equation;
/// - Shift copies full path / raw value / copy text;
/// - Simultaneous Ctrl+Shift deterministically prioritizes safe read-only Ctrl action (Reveal / CopyExpression)
///   and never triggers elevation or risky execution;
/// - Alt+1..9 numeric shortcuts NEVER trigger elevation or alternate destructive modes;
/// - Risky executable/script/shortcut files matched as generic files default to safe Reveal-in-Explorer only,
///   unknown file types and paths with trailing dots are guarded as well.
/// </summary>
public static class RedbrimModifierPolicy
{
    // Only these generic documents may reach ShellExecute. Applications use a separate catalog.
    private static readonly HashSet<string> OpenableDocuments = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".log", ".pdf", ".docx", ".xlsx", ".pptx", ".csv", ".odt", ".ods", ".odp",
        ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".tif", ".tiff", ".heic",
        ".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg", ".mp4", ".mov", ".mkv", ".avi", ".webm"
    };

    public static bool IsRiskyFilePath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || filePath.EndsWith('.') || filePath.EndsWith(' ')) return true;
        var offset = filePath.Length >= 3 && char.IsAsciiLetter(filePath[0]) && filePath[1] == ':' &&
            filePath[2] is '\\' or '/' ? 2 : 0;
        return filePath.AsSpan(offset).Contains(':') || !OpenableDocuments.Contains(Path.GetExtension(filePath));
    }

    /// <summary>
    /// Resolves the live subtitle, badge hint, and effective action for a result under the given modifier state.
    /// </summary>
    public static ModifierResolution Resolve(
        ModifierTargetDescriptor target,
        ModifierKeyMask rawModifiers,
        bool isNumericShortcut = false)
    {
        ArgumentNullException.ThrowIfNull(target);

        // Hard safety rule: Alt+1..9 quick launch MUST NOT leak Alt into action execution (zero accidental elevation).
        ModifierKeyMask effective = isNumericShortcut
            ? ModifierKeyMask.None
            : rawModifiers & (ModifierKeyMask.Ctrl | ModifierKeyMask.Shift);

        bool hasPath = !string.IsNullOrWhiteSpace(target.FullPath);
        bool isRiskyGenericFile = target.Kind == ResultKind.File && IsRiskyFilePath(target.FullPath);

        // 1. Ctrl modifier (also deterministically takes safe precedence when Ctrl+Shift are held simultaneously):
        // Reveal in Explorer (files/dirs/apps) or Copy full equation (Calculator).
        if ((effective & ModifierKeyMask.Ctrl) != 0)
        {
            if (target.Kind == ResultKind.Calculator)
            {
                string eq = !string.IsNullOrWhiteSpace(target.CalculatorExpression) && !string.IsNullOrWhiteSpace(target.CalculatorRawValue)
                    ? $"{target.CalculatorExpression} = {target.CalculatorRawValue}"
                    : target.CopyText ?? target.DefaultSubtitle;

                return new ModifierResolution(
                    ModifierKeyMask.Ctrl,
                    ResolvedActionKind.CopyExpression,
                    $"复制完整算式：{eq}",
                    "Ctrl · 复制算式",
                    eq,
                    false);
            }

            if (hasPath && target.Kind is ResultKind.File or ResultKind.Directory or ResultKind.Application)
            {
                return new ModifierResolution(
                    ModifierKeyMask.Ctrl,
                    ResolvedActionKind.RevealInExplorer,
                    $"在资源管理器中定位：{target.FullPath}",
                    "Ctrl · 定位",
                    target.FullPath,
                    isRiskyGenericFile);
            }
        }

        // 2. Shift modifier: Copy path / raw numeric result / copy text
        if ((effective & ModifierKeyMask.Shift) != 0)
        {
            if (target.Kind == ResultKind.Calculator)
            {
                string rawVal = target.CalculatorRawValue ?? target.CopyText ?? target.DefaultSubtitle;
                return new ModifierResolution(
                    ModifierKeyMask.Shift,
                    ResolvedActionKind.CopyValue,
                    $"复制纯数值：{rawVal}",
                    "Shift · 复制数值",
                    rawVal,
                    false);
            }

            if (hasPath && target.Kind is ResultKind.File or ResultKind.Directory or ResultKind.Application)
            {
                return new ModifierResolution(
                    ModifierKeyMask.Shift,
                    ResolvedActionKind.CopyPath,
                    $"复制完整路径：{target.FullPath}",
                    "Shift · 复制路径",
                    target.FullPath,
                    isRiskyGenericFile);
            }

            if (!string.IsNullOrWhiteSpace(target.CopyText))
            {
                return new ModifierResolution(
                    ModifierKeyMask.Shift,
                    ResolvedActionKind.CopyValue,
                    $"复制内容：{target.CopyText}",
                    "Shift · 复制",
                    target.CopyText,
                    false);
            }
        }

        // 3. Default (no active modifier, or stripped Alt):
        // Guard risky executable/script/shortcut files matched as generic files -> reveal only, never blindly execute.
        if (isRiskyGenericFile)
        {
            return new ModifierResolution(
                ModifierKeyMask.None,
                ResolvedActionKind.SafeRevealRiskyFile,
                $"安全保护：可执行文件默认在资源管理器中定位（{target.FullPath}）",
                "仅定位",
                target.FullPath,
                true);
        }

        if (target.Kind == ResultKind.Calculator)
        {
            string val = target.CalculatorRawValue ?? target.CopyText ?? target.DefaultSubtitle;
            return new ModifierResolution(
                ModifierKeyMask.None,
                ResolvedActionKind.CopyValue,
                target.DefaultSubtitle,
                null,
                val,
                false);
        }

        if (target.Kind == ResultKind.Command)
        {
            return new ModifierResolution(
                ModifierKeyMask.None,
                ResolvedActionKind.ExecuteCommand,
                target.DefaultSubtitle,
                null,
                target.CopyText,
                false);
        }

        return new ModifierResolution(
            ModifierKeyMask.None,
            ResolvedActionKind.PrimaryOpen,
            target.DefaultSubtitle,
            null,
            target.FullPath ?? target.CopyText,
            false);
    }
}
