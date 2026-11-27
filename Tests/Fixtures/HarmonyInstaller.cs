using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

public struct TestStruct { public int Value; }

public static class TestTargets
{
    [MethodImpl(MethodImplOptions.NoInlining)] public static bool Bool() => false;
    [MethodImpl(MethodImplOptions.NoInlining)] public static int Int() => 1;
    [MethodImpl(MethodImplOptions.NoInlining)] public static int Sensitive() => 7;
    [MethodImpl(MethodImplOptions.NoInlining)] public static TestStruct GuardedStruct() => new TestStruct { Value = 5 };
    [MethodImpl(MethodImplOptions.NoInlining)] public static TestStruct Struct() => new TestStruct { Value = 1 };
}

[HarmonyPatch]
public static class DynamicBoolPatch
{
    public static int Resolutions;
    public static bool Prepared;
    [HarmonyPrepare]
    private static bool Prepare()
    {
        Prepared = true;
        return true;
    }

    [HarmonyTargetMethod]
    private static MethodBase TargetMethod(Harmony instance)
    {
        if (!Prepared || instance.Id != "Spine.Tests.Installer") throw new InvalidOperationException();
        Resolutions++;
        return typeof(TestTargets).GetMethod(nameof(TestTargets.Bool));
    }

    [HarmonyPostfix]
    private static void Postfix(ref bool __result) => __result = true;
}

[HarmonyPatch(typeof(TestTargets), nameof(TestTargets.Int))]
public static class IntPatch
{
    [HarmonyPostfix]
    private static void Postfix(ref int __result) => __result++;
}

[HarmonyPatch(typeof(TestTargets), nameof(TestTargets.Struct))]
public static class StructPatch
{
    [HarmonyPostfix]
    private static void Postfix(ref TestStruct __result) => __result.Value++;
}

public static class BulkTargets
{
    [MethodImpl(MethodImplOptions.NoInlining)] public static TestStruct Struct() => new TestStruct { Value = 3 };
}

[HarmonyPatch(typeof(BulkTargets))]
[HarmonyPatchAll]
public static class BulkStructPatch
{
    public static int Prepares;
    [HarmonyPrepare]
    private static bool Prepare(MethodBase original)
    {
        if (original == null) Prepares++;
        return true;
    }

    [HarmonyPostfix]
    private static void Postfix(ref TestStruct __result) => __result.Value++;
}

[HarmonyPatch(typeof(TestTargets), nameof(TestTargets.Sensitive))]
public static class SensitivePatch
{
    public static bool Prepared;
    public static bool InstallAttempted;
    public static Exception CleanupException;

    [HarmonyPrepare]
    private static bool Prepare() => Prepared = true;

    [HarmonyCleanup]
    private static void Cleanup(Exception exception) => CleanupException = exception;

    [HarmonyPostfix]
    private static void Postfix() => InstallAttempted = true;
}

[HarmonyPatch]
public static class GuardedStructPatch
{
    public static int Resolutions;
    private static bool prepared;
    public static Exception CleanupException;

    [HarmonyPrepare]
    private static bool Prepare() => prepared = true;

    [HarmonyTargetMethod]
    private static MethodBase TargetMethod()
    {
        if (!prepared) throw new InvalidOperationException("Target resolution preceded Prepare.");
        Resolutions++;
        return typeof(TestTargets).GetMethod(nameof(TestTargets.GuardedStruct));
    }

    [HarmonyCleanup]
    private static void Cleanup(Exception exception) => CleanupException = exception;

    [HarmonyPostfix]
    private static void Postfix(ref TestStruct __result) => __result.Value++;
}

[HarmonyPatch(typeof(TestTargets), nameof(TestTargets.Int))]
public static class FailingConsumerPrepare
{
    [HarmonyPrepare]
    private static bool BeforeInstall() => throw new InvalidOperationException("prepare fixture failure");

    [HarmonyPostfix]
    private static void Postfix() { }
}

[HarmonyPatch]
public static class FailingConsumerSelector
{
    [HarmonyTargetMethod]
    private static MethodBase SelectTarget() => throw new InvalidOperationException("selector fixture failure");

    [HarmonyPostfix]
    private static void Postfix() { }
}
