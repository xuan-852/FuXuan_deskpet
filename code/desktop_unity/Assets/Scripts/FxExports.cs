using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine.Scripting;

// Only factories already compiled into the trusted player assembly can be
// selected. The profile supplies an identifier, never a CLR type or method.
[AttributeUsage(AttributeTargets.Method,AllowMultiple=false,Inherited=false)]
public sealed class FxExportAttribute : PreserveAttribute
{
    public string Id { get; }
    public FxExportAttribute(string id) => Id=id;
}

static class FxExports
{
    static readonly Lazy<Dictionary<string,Func<FxUnit>>> factories =
        new Lazy<Dictionary<string,Func<FxUnit>>>(Discover);

    static Dictionary<string,Func<FxUnit>> Discover()
    {
        var result = new Dictionary<string,Func<FxUnit>>(StringComparer.Ordinal);
        const BindingFlags flags = BindingFlags.Static | BindingFlags.DeclaredOnly |
            BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var type in typeof(FxExports).Assembly.GetTypes())
        {
            if (type.ContainsGenericParameters) continue;
            foreach (var method in type.GetMethods(flags))
            {
                if (!method.IsDefined(typeof(FxExportAttribute),false)) continue;
                var id = method.GetCustomAttribute<FxExportAttribute>().Id;
                if (string.IsNullOrWhiteSpace(id) || method.ContainsGenericParameters ||
                    method.ReturnType != typeof(FxUnit) || method.GetParameters().Length != 0)
                    throw new InvalidOperationException("Invalid FxExport on " + type.FullName + "." + method.Name);
                if (result.ContainsKey(id)) throw new InvalidOperationException("Duplicate FxExport " + id);
                result.Add(id,(Func<FxUnit>)method.CreateDelegate(typeof(Func<FxUnit>)));
            }
        }
        return result;
    }

    public static void Register(FxCatalog catalog)
    {
        foreach (var factory in factories.Value) catalog.Register(factory.Key,factory.Value);
    }
}
