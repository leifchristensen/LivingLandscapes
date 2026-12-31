using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using LivingLandscapes.DevTools;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>The hash of reachable code (<see cref="CodeFingerprint"/>) must notice what a method can run, and nothing else.</summary>
public class CodeFingerprintTests
{
    private abstract class Shape { public abstract float Area(); }
    private class Square : Shape { public float Side = 3f; public override float Area() => Side * Helper(); private static float Helper() => 2f; }
    private class Unused { public static void Run() => Console.WriteLine("ll-unused"); }
    private static class Tables { public static readonly float[] Values = { 1f, 2f, 3f, 5f, 8f }; public static float Other() => 4f; }

    private static float Start(Shape shape) => shape.Area() + Tables.Values[1];
    private static int WithLambda(List<int> list) => list.Count(x => InLambda(x));
    private static bool InLambda(int x) => x > "ll-switch".Length;
    private static IEnumerable<int> Iterator() { yield return FromIterator(); }
    private static int FromIterator() => 7;
    private static int UsesIterator() => Iterator().Sum();
    private static T Generic<T>(T value) { InGeneric(); return value; }
    private static void InGeneric() { }
    private static int UsesGeneric() => Generic(1) + Generic("a").Length;

    private static class One { public static float F(float x) { for (int i = 0; i < 9; i++) x = x * 0.5f + 1f; return x; } }
    private static class Two { public static float F(float x) { for (int i = 0; i < 9; i++) x = x * 0.5f + 1f; return x; } }
    private static class OtherConstant { public static float F(float x) { for (int i = 0; i < 9; i++) x = x * 0.25f + 1f; return x; } }
    private static class OtherLoop { public static float F(float x) { for (int i = 0; i < 8; i++) x = x * 0.5f + 1f; return x; } }

    private static MethodInfo Method(Type type, string name) => type.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    private static CodeFingerprint Of(string name) => new CodeFingerprint(typeof(CodeFingerprintTests).Assembly, new[] { Method(typeof(CodeFingerprintTests), name) },
        t => t == typeof(CodeFingerprintTests));
    private static IEnumerable<string> Reached(string name) => Of(name).Methods.Select(m => m.DeclaringType.Name + "." + m.Name);

    [Fact]
    public void AVirtualCallReachesEveryOverrideAndTheStartingValues()
    {
        var reached = Reached(nameof(Start)).ToList();
        Assert.Contains("Square.Area", reached);
        Assert.Contains("Square.Helper", reached);
        Assert.Contains("Square..ctor", reached);
        Assert.Contains("Tables..cctor", reached);
        Assert.DoesNotContain("Tables.Other", reached);
        Assert.DoesNotContain("Unused.Run", reached);
    }

    [Fact]
    public void LambdasIteratorsAndGenericMethodsAreFollowed()
    {
        Assert.Contains("CodeFingerprintTests.InLambda", Reached(nameof(WithLambda)));
        Assert.Contains("CodeFingerprintTests.FromIterator", Reached(nameof(UsesIterator)));
        Assert.Contains("CodeFingerprintTests.InGeneric", Reached(nameof(UsesGeneric)));
        Assert.Single(Of(nameof(UsesGeneric)).Methods, m => m.Name == "Generic");
    }

    [Fact]
    public void TheTextsOfReachedCodeAreListed()
    {
        Assert.Contains("ll-switch", Of(nameof(WithLambda)).Strings);
        Assert.DoesNotContain("ll-unused", Of(nameof(WithLambda)).Strings);
    }

    [Fact]
    public void TheSameCodeGivesTheSameBodyAndAnyConstantChangesIt()
    {
        string one = CodeFingerprint.Body(Method(typeof(One), "F"));
        Assert.NotEmpty(one);
        Assert.Equal(one, CodeFingerprint.Body(Method(typeof(Two), "F")));
        Assert.NotEqual(one, CodeFingerprint.Body(Method(typeof(OtherConstant), "F")));
        Assert.NotEqual(one, CodeFingerprint.Body(Method(typeof(OtherLoop), "F")));
        Assert.Equal(Of(nameof(Start)).Hash, Of(nameof(Start)).Hash);
        Assert.NotEqual(Of(nameof(Start)).Hash, Of(nameof(WithLambda)).Hash);
    }

    /// <summary>Every method of this assembly can be read: no instruction is unknown or misread.</summary>
    [Fact]
    public void EveryMethodOfTheTestAssemblyCanBeRead()
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (MethodBase method in typeof(CodeFingerprintTests).Assembly.GetTypes().SelectMany(t => t.GetMethods(all).Cast<MethodBase>().Concat(t.GetConstructors(all))))
            CodeFingerprint.Body(method);
    }
}
