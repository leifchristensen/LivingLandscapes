using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;

namespace LivingLandscapes.DevTools;

/// <summary>
/// A hash of the code some methods can run, inside one assembly: it stays the same when the assembly is built again or other
/// code changes, and changes with any instruction, constant or starting value these methods can reach.
/// <see cref="SavedTestWorld"/> uses it to tell whether a stored world was made by the code that runs now.
///
/// It follows every method, field and type named in the instructions. A type that is named counts with its fields, its
/// constructors (starting values) and its virtual methods (which other code may call), and so do the types derived from it.
/// It cannot follow methods found by name (reflection); name those as starting points.
/// </summary>
public sealed class CodeFingerprint
{
    private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly Dictionary<short, OpCode> Codes =
        typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)).ToDictionary(c => c.Value);

    private readonly Assembly code;
    private readonly Func<Type, bool> onlyStatic;
    private readonly HashSet<Type> types = new HashSet<Type>();
    private readonly HashSet<MethodBase> methods = new HashSet<MethodBase>();
    private readonly Queue<MethodBase> open = new Queue<MethodBase>();
    private readonly HashSet<string> strings = new HashSet<string>();
    private readonly List<string> parts = new List<string>();

    /// <summary>The types of the assembly the code names.</summary>
    public IReadOnlyCollection<Type> Types => types;

    /// <summary>The methods of the assembly the code can reach.</summary>
    public IReadOnlyCollection<MethodBase> Methods => methods;

    /// <summary>The texts in the reached code, such as the names of launch arguments.</summary>
    public IReadOnlyCollection<string> Strings => strings;

    public string Hash { get; }

    /// <param name="roots">Where the code starts; all in <paramref name="code"/>.</param>
    /// <param name="onlyStatic">Types whose constructors and virtual methods this code does not run, though it names the type.</param>
    public CodeFingerprint(Assembly code, IEnumerable<MethodBase> roots, Func<Type, bool> onlyStatic = null)
    {
        this.code = code;
        this.onlyStatic = onlyStatic ?? (_ => false);
        foreach (MethodBase root in roots)
            Reach(root);
        while (open.Count > 0)
        {
            MethodBase method = open.Dequeue();
            parts.Add(Name(method) + "\n" + Body(method, Reach, s => strings.Add(s)));
        }
        parts.Sort(StringComparer.Ordinal);
        Hash = HashOf(string.Join("\n", parts));
    }

    public static string HashOf(string text)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").Substring(0, 16).ToLowerInvariant();
    }

    private void Reach(MemberInfo member)
    {
        switch (member)
        {
            case Type type:
                Reach(type);
                break;
            case FieldInfo field:
                Reach(field.DeclaringType);
                Reach(field.FieldType);
                break;
            case MethodBase method:
                Reach(method.DeclaringType);
                if (method.IsGenericMethod)
                    foreach (Type argument in method.GetGenericArguments())
                        Reach(argument);
                if (method.Module.Assembly != code)
                    break;
                // The method as written, not one use of it with certain type arguments.
                method = method.Module.ResolveMethod(method.MetadataToken);
                if (!methods.Add(method))
                    break;
                open.Enqueue(method);
                if (method.IsVirtual)
                    foreach (Type derived in code.GetTypes().Where(t => DerivesFrom(t, method.DeclaringType)))
                        Reach(derived);
                break;
        }
    }

    private void Reach(Type type)
    {
        if (type == null || type.IsGenericParameter)
            return;
        if (type.HasElementType)
        {
            Reach(type.GetElementType());
            return;
        }
        if (type.IsGenericType)
        {
            if (!type.IsGenericTypeDefinition)
                foreach (Type argument in type.GetGenericArguments())
                    Reach(argument);
            type = type.GetGenericTypeDefinition();
        }
        if (type.Assembly != code || !types.Add(type))
            return;
        FieldInfo[] fields = type.GetFields(Declared);
        parts.Add($"{type} : {type.BaseType} {string.Join("; ", fields.Select(f => f + (f.IsLiteral ? "=" + f.GetRawConstantValue() : "")))}");
        Reach(type.BaseType);
        foreach (FieldInfo field in fields)
            Reach(field.FieldType);
        if (type.TypeInitializer != null)
            Reach(type.TypeInitializer);
        if (onlyStatic(type))
            return;
        foreach (MethodBase method in type.GetConstructors(Declared).Cast<MethodBase>().Concat(type.GetMethods(Declared).Where(m => m.IsVirtual)))
            Reach(method);
    }

    private static bool DerivesFrom(Type type, Type ancestor)
    {
        bool Same(Type t) => t == ancestor || (t.IsGenericType && t.GetGenericTypeDefinition() == ancestor);
        for (Type t = type.BaseType; t != null; t = t.BaseType)
        {
            if (Same(t))
                return true;
        }
        return ancestor.IsInterface && type.GetInterfaces().Any(Same);
    }

    private static string Name(MemberInfo member) => member is Type type ? type.ToString() : $"{member.DeclaringType}::{member}";

    /// <summary>A method's instructions as text, with names in place of the numbers a build gives to members and texts.</summary>
    public static string Body(MethodBase method, Action<MemberInfo> named = null, Action<string> text = null)
    {
        MethodBody body = method.GetMethodBody();
        if (body == null)
            return "";
        var result = new StringBuilder();
        foreach (LocalVariableInfo local in body.LocalVariables)
        {
            result.Append(local.LocalType).Append(' ');
            named?.Invoke(local.LocalType);
        }
        foreach (ExceptionHandlingClause clause in body.ExceptionHandlingClauses)
            result.Append($"\ntry {clause.Flags} {clause.TryOffset}+{clause.TryLength} {clause.HandlerOffset}+{clause.HandlerLength} {(clause.Flags == ExceptionHandlingClauseOptions.Clause ? clause.CatchType : null)}");
        Type[] typeArguments = method.DeclaringType?.IsGenericType == true ? method.DeclaringType.GetGenericArguments() : null;
        Type[] methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        using var il = new BinaryReader(new MemoryStream(body.GetILAsByteArray()));
        while (il.BaseStream.Position < il.BaseStream.Length)
        {
            short value = il.ReadByte();
            if (value == 0xFE)
                value = unchecked((short)(0xFE00 | il.ReadByte()));
            OpCode op = Codes[value];
            result.Append('\n').Append(op.Name).Append(' ');
            switch (op.OperandType)
            {
                case OperandType.InlineNone:
                    break;
                case OperandType.InlineString:
                    string literal = method.Module.ResolveString(il.ReadInt32());
                    text?.Invoke(literal);
                    result.Append(literal);
                    break;
                case OperandType.InlineMethod:
                case OperandType.InlineField:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                    MemberInfo member = method.Module.ResolveMember(il.ReadInt32(), typeArguments, methodArguments);
                    named?.Invoke(member);
                    result.Append(Name(member));
                    break;
                case OperandType.InlineSig:
                    result.Append(BitConverter.ToString(method.Module.ResolveSignature(il.ReadInt32())));
                    break;
                case OperandType.InlineSwitch:
                    result.Append(BitConverter.ToString(il.ReadBytes(4 * il.ReadInt32())));
                    break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    result.Append(il.ReadByte());
                    break;
                case OperandType.InlineVar:
                    result.Append(il.ReadInt16());
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    result.Append(il.ReadInt64());
                    break;
                default: // four bytes: InlineI, InlineBrTarget, ShortInlineR
                    result.Append(il.ReadInt32());
                    break;
            }
        }
        return result.ToString();
    }
}
