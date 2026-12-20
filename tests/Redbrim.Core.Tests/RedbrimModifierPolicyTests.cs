using Redbrim.Core.Modifiers;
using Xunit;

namespace Redbrim.Core.Tests;

public sealed class RedbrimModifierPolicyTests
{
    [Theory]
    [InlineData("D:\\Downloads\\setup.exe")]
    [InlineData("D:\\Downloads\\setup.exe.")]
    [InlineData("D:\\Downloads\\setup.exe.. ")]
    [InlineData("D:\\Downloads\\installer.MSI")]
    [InlineData("C:\\scripts\\deploy.bat")]
    [InlineData("C:\\scripts\\run.cmd")]
    [InlineData("C:\\scripts\\init.ps1")]
    [InlineData("C:\\scripts\\legacy.vbs")]
    [InlineData("C:\\scripts\\payload.js")]
    [InlineData("C:\\scripts\\saver.SCR")]
    [InlineData("C:\\Users\\Admin\\Desktop\\app.lnk")]
    [InlineData("C:\\Downloads\\dropper.hta")]
    [InlineData("C:\\Downloads\\tweak.reg")]
    [InlineData("C:\\Downloads\\script.wsf")]
    [InlineData("C:\\Downloads\\script.wsh")]
    [InlineData("C:\\Downloads\\dos.com")]
    [InlineData("C:\\Downloads\\old.pif")]
    [InlineData("C:\\Downloads\\encoded.jse")]
    [InlineData("C:\\Downloads\\encoded.vbe")]
    [InlineData(@"D:\docs\unexpected.unknown")]
    [InlineData(@"D:\docs\macro.docm")]
    [InlineData(@"D:\docs\file.exe:notes.txt")]
    [InlineData(@"D:\docs\about")]
    [InlineData(@"D:\docs\settings.diagcab")]
    [InlineData(@"D:\docs\name.txt.")]
    public void RiskyGenericFilesIncludingLnkHtaAndTrailingDotsDefaultToSafeRevealOnly(string path)
    {
        Assert.True(RedbrimModifierPolicy.IsRiskyFilePath(path));

        var target = new ModifierTargetDescriptor(ResultKind.File, path, FullPath: path);
        var res = RedbrimModifierPolicy.Resolve(target, ModifierKeyMask.None);

        Assert.True(res.IsRiskyFileGuarded);
        Assert.Equal(ResolvedActionKind.SafeRevealRiskyFile, res.ActionKind);
        Assert.Equal(path, res.ActionPayload);
        Assert.Contains("定位", res.DisplaySubtitle);
    }

    [Fact]
    public void SafeDocumentFileAndIndexedApplicationAllowPrimaryOpen()
    {
        var doc = new ModifierTargetDescriptor(ResultKind.File, "D:\\docs\\report.docx", FullPath: "D:\\docs\\report.docx");
        var docRes = RedbrimModifierPolicy.Resolve(doc, ModifierKeyMask.None);
        Assert.False(docRes.IsRiskyFileGuarded);
        Assert.Equal(ResolvedActionKind.PrimaryOpen, docRes.ActionKind);

        var app = new ModifierTargetDescriptor(ResultKind.Application, "Chrome", FullPath: "C:\\Program Files\\Chrome\\chrome.exe");
        var appRes = RedbrimModifierPolicy.Resolve(app, ModifierKeyMask.None);
        Assert.False(appRes.IsRiskyFileGuarded);
        Assert.Equal(ResolvedActionKind.PrimaryOpen, appRes.ActionKind);
    }

    [Fact]
    public void CtrlRevealsFilesAndCopiesCalculatorEquation()
    {
        var file = new ModifierTargetDescriptor(ResultKind.File, "report.pdf", FullPath: "D:\\work\\report.pdf");
        var fileCtrl = RedbrimModifierPolicy.Resolve(file, ModifierKeyMask.Ctrl);
        Assert.Equal(ResolvedActionKind.RevealInExplorer, fileCtrl.ActionKind);
        Assert.Contains("定位", fileCtrl.DisplaySubtitle);
        Assert.Equal("Ctrl · 定位", fileCtrl.BadgeHint);

        var calc = ModifierTargetDescriptor.ForCalculator("24*365", "8760");
        var calcCtrl = RedbrimModifierPolicy.Resolve(calc, ModifierKeyMask.Ctrl);
        Assert.Equal(ResolvedActionKind.CopyExpression, calcCtrl.ActionKind);
        Assert.Equal("24*365 = 8760", calcCtrl.ActionPayload);
    }

    [Fact]
    public void ShiftCopiesPathOrRawCalculatorValue()
    {
        var dir = new ModifierTargetDescriptor(ResultKind.Directory, "Projects", FullPath: "D:\\dev\\works");
        var dirShift = RedbrimModifierPolicy.Resolve(dir, ModifierKeyMask.Shift);
        Assert.Equal(ResolvedActionKind.CopyPath, dirShift.ActionKind);
        Assert.Equal("D:\\dev\\works", dirShift.ActionPayload);
        Assert.Equal("Shift · 复制路径", dirShift.BadgeHint);

        var calc = ModifierTargetDescriptor.ForCalculator("24*365", "8760");
        var calcShift = RedbrimModifierPolicy.Resolve(calc, ModifierKeyMask.Shift);
        Assert.Equal(ResolvedActionKind.CopyValue, calcShift.ActionKind);
        Assert.Equal("8760", calcShift.ActionPayload);
    }

    [Fact]
    public void SimultaneousCtrlAndShiftDeterministicallyPrioritizesSafeCtrlAction()
    {
        var file = new ModifierTargetDescriptor(ResultKind.File, "setup.exe", FullPath: "D:\\Downloads\\setup.exe");
        var res = RedbrimModifierPolicy.Resolve(file, ModifierKeyMask.Ctrl | ModifierKeyMask.Shift);
        Assert.Equal(ModifierKeyMask.Ctrl, res.EffectiveModifiers);
        Assert.Equal(ResolvedActionKind.RevealInExplorer, res.ActionKind);
        Assert.True(res.IsRiskyFileGuarded);
    }

    [Fact]
    public void AltNumericShortcutStripsAltAndNeverElevates()
    {
        var app = new ModifierTargetDescriptor(ResultKind.Application, "VS Code", FullPath: "C:\\Apps\\Code.exe");
        var res = RedbrimModifierPolicy.Resolve(app, ModifierKeyMask.Alt, isNumericShortcut: true);
        Assert.Equal(ModifierKeyMask.None, res.EffectiveModifiers);
        Assert.Equal(ResolvedActionKind.PrimaryOpen, res.ActionKind);
    }
}
