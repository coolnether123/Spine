#requires -Version 7.0
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$source = Get-Content -Raw (Join-Path $root 'Source/Spine/UI/SettingsFramework/SettingWidgets.cs')
$helpers = [regex]::Match(
    $source,
    '(?ms)^        internal const float ScopedControlHeight = 24f;.*?(?=^        /// <summary>)').Value
if (-not $helpers) { throw 'Missing setting widget geometry helpers.' }
if ([regex]::Matches($source, 'GetControlRects\(rect, 0\.(?:48|38)f, out labelRect, out \w+\);').Count -ne 7) {
    throw 'All seven value widgets must use the scoped control-column boundary.'
}
if ($source -notmatch 'DrawSubheader\(rect, label, color\);' -or
    $source -notmatch 'DrawSubheader\(labelRect, label, headerColor\);') {
    throw 'Subsection headings must retain the existing subheader rendering boundary.'
}

Add-Type -TypeDefinition (@'
using System;
public struct Rect {
    public float x, y, width, height;
    public Rect(float x, float y, float width, float height) {
        this.x=x; this.y=y; this.width=width; this.height=height;
    }
    public float xMax { get { return x+width; } }
    public Rect RightPart(float fraction) {
        float partWidth=width*fraction;
        return new Rect(xMax-partWidth, y, partWidth, height);
    }
}
public static class Mathf {
    public static float Max(float a, float b) { return Math.Max(a, b); }
    public static float Min(float a, float b) { return Math.Min(a, b); }
}
public static class SettingWidgets {
'@ + $helpers + @'
}
public static class SettingWidgetGeometryContract {
    static int assertions;
    static void Require(bool condition, string message) {
        assertions++;
        if (!condition) throw new Exception(message);
    }
    static bool Equal(float left, float right) { return Math.Abs(left-right) < .001f; }
    static void SameRect(Rect actual, Rect expected, string message) {
        Require(Equal(actual.x,expected.x) && Equal(actual.y,expected.y) &&
            Equal(actual.width,expected.width) && Equal(actual.height,expected.height), message);
    }
    public static string Run() {
        Rect label, control;
        Rect[] rows = {
            new Rect(700, 50, 500, 32),
            new Rect(720, 50, 480, 32),
            new Rect(740, 50, 460, 32)
        };
        SettingWidgets.BeginControlColumn(927);
        foreach (Rect row in rows) {
            SettingWidgets.GetControlRects(row, .48f, out label, out control);
            Require(Equal(control.x,927) && Equal(control.xMax,row.xMax),
                "the fixed control column is independent of hierarchy indent");
            Require(Equal(label.x,row.x) && Equal(label.xMax,921),
                "the label ends six pixels before the control");
        }
        SettingWidgets.CalculateControlRects(new Rect(900,50,300,32),927,.48f,out label,out control);
        SameRect(control,new Rect(900,50,300,32).RightPart(.48f),"a short label falls back");
        SettingWidgets.CalculateControlRects(new Rect(700,50,270,32),927,.38f,out label,out control);
        SameRect(control,new Rect(700,50,270,32).RightPart(.38f),"a short control falls back");
        SettingWidgets.CalculateControlRects(new Rect(881,50,106,32),927,.48f,out label,out control);
        Require(Equal(label.width,40) && Equal(control.width,60),"minimum widths are inclusive");

        SettingWidgets.BeginControlColumn(900);
        SettingWidgets.GetControlRects(rows[0],.48f,out label,out control);
        Require(Equal(control.x,900),"begin replaces an active column");
        SettingWidgets.EndControlColumn();
        SettingWidgets.EndControlColumn();
        foreach (float fraction in new[] { .48f, .38f }) {
            SettingWidgets.GetControlRects(rows[0],fraction,out label,out control);
            Rect expected=rows[0].RightPart(fraction);
            SameRect(control,expected,"unscoped control equals RightPart");
            Require(Equal(label.xMax,expected.x-6),"unscoped label preserves its gap");
        }

        Rect swatch, button;
        SettingWidgets.GetColorControlRects(rows[0],true,out swatch,out button);
        Require(Equal(button.xMax,rows[0].xMax) && Equal(button.width,60),
            "scoped Edit ends at row right");
        Require(Equal(swatch.width,24) && Equal(swatch.xMax+4,button.x),
            "scoped swatch is 24 wide with a four-pixel gap");
        Require(Equal(button.height,24) && Equal(swatch.height,24) &&
            Equal(button.y,54) && Equal(swatch.y,54),"scoped color controls are centered at 24 high");
        SettingWidgets.GetColorControlRects(rows[0],false,out swatch,out button);
        SameRect(swatch,new Rect(1104,52,28,28),"unscoped swatch retains its original geometry");
        SameRect(button,new Rect(1136,52,60,28),"unscoped Edit retains its four-pixel right inset");

        Rect centered=SettingWidgets.CenteredControlRect(
            new Rect(927,50,273,32),SettingWidgets.ScopedControlHeight);
        SameRect(centered,new Rect(927,54,273,24),"scoped enum and Add buttons center at 24 high");
        Rect minus, plus, input;
        SettingWidgets.GetNumericControlRects(
            new Rect(927,50,273,32),true,out minus,out plus,out input);
        Require(Equal(minus.x,927) && Equal(minus.y,55) && Equal(minus.height,22) && Equal(input.xMax,927+98),
            "scoped numeric controls start at the column and keep the 98px footprint consumers reserve");
        SettingWidgets.GetNumericControlRects(
            new Rect(927,50,80,32),true,out minus,out plus,out input);
        Require(Equal(input.xMax,1007) && Equal(minus.x,1007-98),
            "a scoped numeric footprint never paints past the rect the caller reserved");
        SettingWidgets.GetNumericControlRects(
            new Rect(927,50,273,32),false,out minus,out plus,out input);
        Require(Equal(minus.y,55) && Equal(minus.height,22) && Equal(input.height,22),
            "unscoped numeric controls remain 22 high");
        return "PASS: setting widget geometry, " + assertions + " assertions.";
    }
}
'@)
[SettingWidgetGeometryContract]::Run()
