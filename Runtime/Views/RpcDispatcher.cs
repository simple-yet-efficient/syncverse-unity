using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace SyncVerse {
    /// <summary>
    /// Finds and invokes <c>[SyncRPC]</c> methods on the behaviours of a view. Reflection results are cached per
    /// type. Uses MethodInfo.Invoke only, so it works under IL2CPP (keep RPC methods from being stripped with
    /// link.xml or [Preserve] if you strip aggressively).
    /// </summary>
    public static class RpcDispatcher {
        sealed class TypeInfo {
            public readonly Dictionary<string, List<MethodInfo>> Methods = new Dictionary<string, List<MethodInfo>> ();
        }

        static readonly Dictionary<Type, TypeInfo> cache = new Dictionary<Type, TypeInfo> ();
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        static TypeInfo Get (Type type) {
            if (cache.TryGetValue (type, out var info)) return info;
            info = new TypeInfo ();
            for (var t = type; t != null && t != typeof (MonoBehaviour) && t != typeof (object); t = t.BaseType) {
                foreach (var method in t.GetMethods (Flags)) {
                    if (method.GetCustomAttribute<SyncRPCAttribute> (true) == null) continue;
                    if (!info.Methods.TryGetValue (method.Name, out var list)) info.Methods[method.Name] = list = new List<MethodInfo> ();
                    list.Add (method);
                }
            }
            cache[type] = info;
            return info;
        }

        /// <summary>Invokes every matching [SyncRPC] method on the view's behaviours. Logs when nothing matched.</summary>
        public static void Invoke (SyncVerseView view, string method, object[] args, SyncVerseMessageInfo info) {
            if (view == null) return;
            args = args ?? RpcArgs.Empty;
            var behaviours = view.RpcBehaviours;
            bool invoked = false;
            bool nameFound = false;
            for (int i = 0; i < behaviours.Length; i++) {
                var behaviour = behaviours[i];
                if (behaviour == null) continue;
                var typeInfo = Get (behaviour.GetType ());
                if (!typeInfo.Methods.TryGetValue (method, out var candidates)) continue;
                nameFound = true;
                for (int c = 0; c < candidates.Count; c++) {
                    if (!TryBuildArguments (candidates[c], args, info, out var call)) continue;
                    try {
                        candidates[c].Invoke (behaviour, call);
                    } catch (TargetInvocationException ex) {
                        Debug.LogException (ex.InnerException ?? ex, behaviour);
                    }
                    invoked = true;
                }
            }
            if (!invoked) {
                if (nameFound) SyncVerseLog.Error ($"RPC '{method}' on '{view.name}': no overload takes {args.Length} argument(s) of types [{Describe (args)}]");
                else SyncVerseLog.Error ($"RPC '{method}' on '{view.name}': no [SyncRPC] method with that name on any component");
            }
        }

        static bool TryBuildArguments (MethodInfo method, object[] args, SyncVerseMessageInfo info, out object[] call) {
            call = null;
            var parameters = method.GetParameters ();
            bool wantsInfo = parameters.Length > 0 && parameters[parameters.Length - 1].ParameterType == typeof (SyncVerseMessageInfo);
            int expected = wantsInfo ? parameters.Length - 1 : parameters.Length;
            if (expected != args.Length) return false;
            call = new object[parameters.Length];
            for (int i = 0; i < expected; i++) {
                if (!TryConvert (args[i], parameters[i].ParameterType, out call[i])) return false;
            }
            if (wantsInfo) call[parameters.Length - 1] = info;
            return true;
        }

        static bool TryConvert (object value, Type target, out object result) {
            result = value;
            if (value == null) return !target.IsValueType || Nullable.GetUnderlyingType (target) != null;
            if (target.IsInstanceOfType (value)) return true;
            var underlying = Nullable.GetUnderlyingType (target) ?? target;
            if (underlying.IsEnum) {
                if (value is IConvertible) {
                    try { result = Enum.ToObject (underlying, Convert.ToInt64 (value)); return true; } catch { return false; }
                }
                return false;
            }
            if (underlying.IsPrimitive && value is IConvertible && value.GetType ().IsPrimitive) {
                try { result = Convert.ChangeType (value, underlying); return true; } catch { return false; }
            }
            return false;
        }

        static string Describe (object[] args) {
            var parts = new string[args.Length];
            for (int i = 0; i < args.Length; i++) parts[i] = args[i]?.GetType ().Name ?? "null";
            return string.Join (", ", parts);
        }

        /// <summary>Drops cached reflection data (useful after hot reload in the editor).</summary>
        public static void ClearCache () {
            cache.Clear ();
        }
    }
}
