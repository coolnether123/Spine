#requires -Version 7.0
$ErrorActionPreference = 'Stop'
$source = Get-Content -Raw (Join-Path (Split-Path -Parent $PSScriptRoot) 'Source/Spine/UI/SettingsFramework/SettingsListDrawer.cs')
$widget = [regex]::Match($source, '(?ms)^    internal sealed class SettingsSearchWidget\s*\{.*?^    }').Value
if (-not $widget) { throw 'Missing settings search control.' }
if ($source -notmatch '_searchWidget.OnGUI\(searchRect, \(\) => \{ \}, ClearSearch\);') {
    throw 'The clear control must call the existing drawer reset path.'
}
Add-Type -TypeDefinition (@'
using System;
using System.Collections.Generic;
public struct Vector2 { public float x, y; public Vector2(float x, float y) { this.x=x; this.y=y; } }
public struct Rect {
    public float x,y,width,height;
    public Rect(float x,float y,float width,float height) { this.x=x; this.y=y; this.width=width; this.height=height; }
    public float xMax { get { return x+width; } }
    public Vector2 center { get { return new Vector2(x+width/2,y+height/2); } }
    public bool Contains(Vector2 p) { return p.x>=x && p.x<xMax && p.y>=y && p.y<y+height; }
}
public struct Color {
    public float r,g,b;
    public Color(float r,float g,float b) { this.r=r; this.g=g; this.b=b; }
    public static Color white { get { return new Color(1,1,1); } }
}
public enum TextAnchor { UpperLeft, MiddleLeft }
public static class Text { public static TextAnchor Anchor; }
public class Texture2D { }
public static class ContentFinder<T> where T:new() { public static T Get(string path) { return new T(); } }
public static class Mathf {
    public static float Min(float a,float b) { return Math.Min(a,b); }
    public static float Max(float a,float b) { return Math.Max(a,b); }
}
public static class GUI {
    public static Color color;
    public static bool enabled = true;
    public static int TextureDraws;
    public static string NextName, Focused;
    public static void SetNextControlName(string value) { NextName=value; }
    public static string GetNameOfFocusedControl() { return Focused; }
    public static void FocusControl(string value) { Focused=value; }
    public static void DrawTexture(Rect rect, Texture2D texture) { TextureDraws++; }
}
public static class Mouse { public static bool IsOver(Rect rect) { return false; } }
public static class TooltipHandler { public static void TipRegion(Rect rect,string text) { } }
public static class Widgets {
    public static string NextInput;
    public static Rect InputRect, ClearRect;
    public static Vector2? Click;
    public static readonly List<string> Labels = new List<string>();
    public static int ClearDraws;
    public static string TextField(Rect rect, string value) { InputRect=rect; return NextInput ?? value; }
    public static void Label(Rect rect,string value) { Labels.Add(value); }
    public static bool ButtonInvisible(Rect rect, bool doMouseoverSound) { ClearRect=rect; ClearDraws++; return GUI.enabled && Click.HasValue && rect.Contains(Click.Value); }
}
internal sealed class SettingsSearchFilter { internal string Text = ""; }
'@ + $widget + @'
public static class SearchControlContract {
    static int assertions;
    static void Require(bool condition,string message) { assertions++; if(!condition) throw new Exception(message); }
    public static string Run() {
        var widget = new SettingsSearchWidget();
        var rect = new Rect(10,20,120,30);
        int clears=0, changes=0;
        Action clear = () => { widget.Reset(); clears++; };
        GUI.color=new Color(.2f,.3f,.4f);
        Text.Anchor=TextAnchor.UpperLeft;
        widget.OnGUI(rect,()=>changes++,clear);
        Require(Widgets.Labels.Contains("Search settings") && GUI.TextureDraws==0,"empty unfocused field shows only the prompt");
        Require(Widgets.ClearDraws==1 && GUI.enabled,"empty search reserves the clear button control ID without disabling the input");
        Widgets.Click=Widgets.ClearRect.center;
        widget.OnGUI(rect,()=>changes++,clear);
        Require(clears==0 && Widgets.ClearDraws==2,"the empty clear slot does not intercept clicks");
        Widgets.Click=null;
        Require(GUI.color.r==.2f && Text.Anchor==TextAnchor.UpperLeft,"drawing restores caller state");
        GUI.FocusControl(GUI.NextName);
        Widgets.Labels.Clear();
        widget.OnGUI(rect,()=>changes++,clear);
        Require(Widgets.Labels.Count==0,"focused empty field suppresses the prompt");
        Widgets.NextInput="header";
        widget.OnGUI(rect,()=>changes++,clear);
        Widgets.NextInput=null;
        Require(widget.filter.Text=="header" && changes==1,"typing retains normal input behavior");
        widget.OnGUI(rect,()=>changes++,clear);
        Require(Widgets.InputRect.xMax==Widgets.ClearRect.xMax && Widgets.ClearRect.xMax==rect.xMax,"clear sits inside the right edge of the field");
        Require(Widgets.ClearDraws==5 && GUI.TextureDraws==1,"the button keeps its place in the control sequence and shows its icon only with text");
        Widgets.Click=new Vector2(Widgets.ClearRect.x-.1f,25);
        widget.OnGUI(rect,()=>changes++,clear);
        Require(clears==0 && widget.filter.Text=="header","clicking the input cannot clear search");
        Widgets.Click=Widgets.ClearRect.center;
        widget.OnGUI(rect,()=>changes++,clear);
        Require(clears==1 && widget.filter.Text=="","clear invokes the supplied reset exactly once");
        Require(GUI.Focused==GUI.NextName,"clearing leaves typing focus in the same search field");
        Widgets.Click=null;
        widget.filter.Text="x";
        widget.OnGUI(new Rect(0,0,12,20),()=>changes++,clear);
        Require(Widgets.InputRect.width>=0 && Widgets.ClearRect.width>=0 && Widgets.ClearRect.xMax==12,"narrow hit areas remain bounded");
        int previousDraws=Widgets.ClearDraws;
        widget.OnGUI(new Rect(0,0,0,20),()=>changes++,clear);
        Require(Widgets.ClearDraws==previousDraws && Widgets.InputRect.width==0,"zero width has no clear hit area");
        return "PASS: settings search control, " + assertions + " assertions.";
    }
}
'@)
[SearchControlContract]::Run()
