using System.Collections;
using System.Reflection;

namespace tests;

/// <summary>Strict interface double that verifies one persistence call or requires zero calls.</summary>
/// <typeparam name="T">The interface implemented by the generated proxy.</typeparam>
/// <remarks>
/// Use the double in a using scope so disposal also catches an expected call that never occurred.
/// Each test configures its own double and supplies the exact result the controller receives.
/// </remarks>
public class SingleCall<T> : DispatchProxy, IDisposable where T : class
{
    private string? methodName;
    private object?[] expectedArguments = [];
    private object? response;
    private int calls;

    /// <summary>The interface instance injected into the controller.</summary>
    public T Object { get; private set; } = null!;

    /// <summary>Creates a double with one expected method, argument sequence, and return value.</summary>
    /// <param name="method">The expected interface method name.</param>
    /// <param name="result">The value returned to the caller, including a task for an async call.</param>
    /// <param name="arguments">Expected arguments in signature order.</param>
    /// <returns>The double that owns the proxy and its expectations.</returns>
    public static SingleCall<T> Expect(string method, object? result, params object?[] arguments)
    {
        var stub = NoCalls();
        stub.methodName = method;
        stub.expectedArguments = arguments;
        stub.response = result;
        return stub;
    }

    /// <summary>Creates a double that fails if the controller invokes any interface method.</summary>
    public static SingleCall<T> NoCalls()
    {
        var proxy = Create<T, SingleCall<T>>();
        var stub = (SingleCall<T>)(object)proxy;
        stub.Object = proxy;
        return stub;
    }

    /// <summary>Checks an intercepted call and returns the configured result.</summary>
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        Assert.AreEqual(methodName, targetMethod?.Name, "Unexpected store call.");
        Assert.AreEqual(0, calls++, "The store was called more than once.");
        Assert.AreEqual(expectedArguments.Length, args?.Length ?? 0);
        for (var index = 0; index < expectedArguments.Length; index++)
        {
            // Exercise a callback when supplied, otherwise compare values (including arrays) structurally.
            if (expectedArguments[index] is Action<object?> verify) verify(args![index]);
            else Assert.IsTrue(StructuralComparisons.StructuralEqualityComparer.Equals(expectedArguments[index], args![index]),
                $"Unexpected argument {index} for {targetMethod?.Name}.");
        }
        return response;
    }

    /// <summary>Verifies the total call count when the test leaves its using scope.</summary>
    public void Dispose() => Assert.AreEqual(methodName is null ? 0 : 1, calls, methodName);
}
