#requires -Version 7.0
param([Parameter(Mandatory)][string[]]$EngineNumericNames)
$ErrorActionPreference = 'Stop'
$drawer = Get-Content -Raw "$PSScriptRoot/../Source/Spine/UI/SettingsFramework/SettingsListDrawer.cs"
$methods = foreach ($name in 'OverlapsViewport','PointerOverVisibleControl','ReleaseNumericFocusAfterScroll','BeforeSettingsClose','EndHoveredColorPreview') {
    $method = [regex]::Match($drawer, "(?ms)^        private [^\r\n]*\b$name\(.*?(?:=>[^;]*;|^        })")
    if (!$method.Success) { throw "Missing production method $name" }
    $method.Value
}

# Run the production methods with deterministic GUI and window adapters.
Add-Type -TypeDefinition (@'
using System;
using System.Collections.Generic;
using System.Linq;

public sealed class SettingsViewportFixture
{
    sealed class Window {}
    sealed class Definition {}
    struct Vector { public float y; }
    struct Rect { public bool ContainsPointer; }
    static class Mouse { internal static bool IsOver(Rect rect) => rect.ContainsPointer; }
    static class GUI
    {
        internal static string Focus;
        internal static string GetNameOfFocusedControl() => Focus;
    }
    static class GUIUtility { internal static int keyboardControl; }
    static class MMLog { internal static void WarnOnce(string key, string message) => throw new Exception(message); }
    sealed class PreviewSink
    {
        public int Restores;
        public float LastValue;
        internal void Restore(Definition definition, object settings, float value)
        {
            if (definition == null || settings == null) throw new Exception("Lost preview state.");
            LastValue = value;
            Restores++;
        }
    }
    private Vector _scrollPosition;
    private float _lastListScrollY;
    private readonly HashSet<string> _drawnNumericControls = new HashSet<string>(StringComparer.Ordinal);
    private static readonly Dictionary<SettingsViewportFixture, Window> HoveredPreviewWindows = new Dictionary<SettingsViewportFixture, Window>();
    private bool _hoveredColorPreviewActive;
    private Definition _hoveredColorPreviewDefinition;
    private object _hoveredColorPreviewSettingsObject;
    private float _hoveredColorPreviewOriginal;
    private PreviewSink ColorPreviewTransactionSink;

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void Run(string engineName)
    {
        Require(!OverlapsViewport(0, 20, 20, 40), "Row touching only the top edge was drawn.");
        Require(!OverlapsViewport(60, 80, 20, 40), "Row touching only the bottom edge was drawn.");
        Require(OverlapsViewport(0, 21, 20, 40), "Partially visible top row was culled.");
        Require(OverlapsViewport(59, 80, 20, 40), "Partially visible bottom row was culled.");
        Require(!OverlapsViewport(0, 80, 20, 0), "An empty viewport drew a row.");

        var hit = new Rect { ContainsPointer = true };
        Require(!PointerOverVisibleControl(false, hit), "A clipped control reacted to the pointer.");
        Require(PointerOverVisibleControl(true, hit), "A visible control missed the pointer.");
        Require(!PointerOverVisibleControl(true, new Rect()), "A row reacted to a different control's pointer.");

        var drawer = new SettingsViewportFixture();
        drawer._drawnNumericControls.Add(engineName);
        GUI.Focus = engineName;
        GUIUtility.keyboardControl = 42;
        drawer.ReleaseNumericFocusAfterScroll();
        Require(GUIUtility.keyboardControl == 42, "A stationary list cleared numeric focus.");
        drawer._scrollPosition.y = 35;
        drawer.ReleaseNumericFocusAfterScroll();
        Require(GUIUtility.keyboardControl == 0, "Scrolling can pass numeric focus to a culled row's replacement.");
        GUI.Focus = "Spine.Search";
        GUIUtility.keyboardControl = 20;
        drawer._scrollPosition.y = 80;
        drawer.ReleaseNumericFocusAfterScroll();
        Require(GUIUtility.keyboardControl == 20, "List scrolling cleared search focus.");

        var settings = new Window();
        drawer.ColorPreviewTransactionSink = new PreviewSink();
        drawer._hoveredColorPreviewActive = true;
        drawer._hoveredColorPreviewDefinition = new Definition();
        drawer._hoveredColorPreviewSettingsObject = new object();
        drawer._hoveredColorPreviewOriginal = 0.5f;
        HoveredPreviewWindows[drawer] = settings;
        BeforeSettingsClose(new Window());
        Require(drawer.ColorPreviewTransactionSink.Restores == 0, "Closing another window restored the preview.");
        BeforeSettingsClose(settings);
        Require(drawer.ColorPreviewTransactionSink.Restores == 1 &&
            drawer.ColorPreviewTransactionSink.LastValue == 0.5f &&
            !HoveredPreviewWindows.ContainsKey(drawer), "Settings close left the preview applied.");
        BeforeSettingsClose(settings);
        Require(drawer.ColorPreviewTransactionSink.Restores == 1, "Window close restored the preview twice.");
    }
'@ + ($methods -join [Environment]::NewLine) + '}')
foreach ($name in $EngineNumericNames) { [SettingsViewportFixture]::Run($name) }
$assertions = 14 * $EngineNumericNames.Count
"PASS: viewport culling, pointer gating, numeric focus and colour preview close ($assertions assertions)."
