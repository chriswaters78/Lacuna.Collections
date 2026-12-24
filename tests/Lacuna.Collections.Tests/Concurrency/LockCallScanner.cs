using System.Reflection;
using System.Reflection.Emit;

namespace Lacuna.Collections.Tests.Concurrency;

/// <summary>
/// Reads the IL of a set of types and reports every call to a lock: <c>lock</c> (which compiles to
/// <see cref="Monitor"/> or <see cref="Lock"/>), <see cref="SpinLock"/>, <see cref="Mutex"/>, a semaphore, a
/// reader-writer lock, or any <see cref="WaitHandle"/>.
/// </summary>
/// <remarks>
/// <para>
/// It follows calls into the scanned types' own assembly, so a lock taken in a shared internal helper counts
/// against every type that calls it. It doesn't follow calls into other assemblies: the BCL members the
/// lock-free types use (<see cref="Interlocked"/>, <see cref="Volatile"/>, <see cref="Thread.SpinWait(int)"/>,
/// <see cref="Thread.Yield"/>, <see cref="SpinWait"/>) are known not to lock.
/// </para>
/// <para>
/// Every method-token operand is resolved, which covers <c>call</c>, <c>callvirt</c>, <c>newobj</c>,
/// <c>ldftn</c> and <c>ldvirtftn</c> (a delegate made from a locking method).
/// </para>
/// </remarks>
internal static class LockCallScanner
{
    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Type[] s_lockTypes =
    [
        typeof(Monitor), typeof(Lock), typeof(Lock.Scope), typeof(SpinLock), typeof(SemaphoreSlim),
        typeof(ReaderWriterLock), typeof(ReaderWriterLockSlim), typeof(WaitHandle),
    ];

    private static readonly Dictionary<short, OpCode> s_opCodes = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => o.Value);

    /// <summary>
    /// Returns a line per lock call reachable from the methods of <paramref name="roots"/> (and their nested
    /// types), naming the method that makes the call and the member it calls.
    /// </summary>
    public static IReadOnlyList<string> FindLockCalls(IEnumerable<Type> roots)
    {
        var found = new List<string>();
        var queue = new Queue<MethodBase>();
        var seen = new HashSet<(Module, int)>();

        foreach (Type root in roots)
        {
            foreach (Type type in WithNested(root))
            {
                foreach (MethodBase method in type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
                {
                    if (seen.Add((method.Module, method.MetadataToken)))
                    {
                        queue.Enqueue(method);
                    }
                }
            }
        }

        while (queue.TryDequeue(out MethodBase? method))
        {
            foreach (MethodBase callee in CalledMethods(method))
            {
                if (IsLock(callee.DeclaringType))
                {
                    found.Add($"{Describe(method)} calls {Describe(callee)}");
                }
                else if (callee.Module.Assembly == method.Module.Assembly && seen.Add((callee.Module, callee.MetadataToken)))
                {
                    queue.Enqueue(callee);
                }
            }
        }

        return found;
    }

    /// <summary>
    /// Returns a line per direct call, from a method of <paramref name="root"/> or its nested types (lambdas
    /// included), to a method or constructor <paramref name="isTarget"/> accepts. Calls aren't followed.
    /// </summary>
    public static IReadOnlyList<string> FindDirectCalls(Type root, Func<MethodBase, bool> isTarget) =>
    [
        .. from type in WithNested(root)
           from method in type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared))
           from callee in CalledMethods(method)
           where isTarget(callee)
           select $"{root.Name}: {Describe(method)} calls {Describe(callee)}",
    ];

    private static IEnumerable<Type> WithNested(Type type) =>
        type.GetNestedTypes(Declared).SelectMany(WithNested).Prepend(type);

    private static bool IsLock(Type? type)
    {
        for (; type is not null; type = type.BaseType)
        {
            Type definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
            if (s_lockTypes.Contains(definition))
            {
                return true;
            }
        }

        return false;
    }

    private static string Describe(MethodBase method) => $"{method.DeclaringType?.Name}.{method.Name}";

    /// <summary>Decodes a method's IL and resolves every method-token operand.</summary>
    private static IEnumerable<MethodBase> CalledMethods(MethodBase method)
    {
        byte[]? il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null)
        {
            yield break;
        }

        Type[]? typeArguments = method.DeclaringType is { IsGenericType: true } declaring ? declaring.GetGenericArguments() : null;
        Type[]? methodArguments = method is MethodInfo { IsGenericMethod: true } ? method.GetGenericArguments() : null;

        int position = 0;
        while (position < il.Length)
        {
            short value = il[position++];
            if (value == 0xFE)
            {
                value = unchecked((short)(0xFE00 | il[position++]));
            }

            OpCode opCode = s_opCodes[value];
            int operandSize = opCode.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
                _ => 4,
            };

            if (opCode.OperandType == OperandType.InlineMethod)
            {
                int token = BitConverter.ToInt32(il, position);
                yield return method.Module.ResolveMethod(token, typeArguments, methodArguments)!;
            }

            position += operandSize;
        }
    }
}
