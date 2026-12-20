using System.Reflection;
using System.Runtime.ExceptionServices;

namespace ProgramFinder.Core;

internal static class ComDispatch
{
    public static object? Call(object target, string name, params object[] args) =>
        Invoke(target, name, BindingFlags.InvokeMethod, args);

    public static object? Get(object target, string name, params object[] args) =>
        Invoke(target, name, BindingFlags.GetProperty, args);

    public static void Release(object? target)
    {
        if (target != null && System.Runtime.InteropServices.Marshal.IsComObject(target))
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(target);
    }

    private static object? Invoke(object target, string name, BindingFlags kind, object[] args)
    {
        try
        {
            return target.GetType().InvokeMember(
                name,
                kind | BindingFlags.Public | BindingFlags.Instance,
                binder: null,
                target,
                args.Length == 0 ? null : args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
}
