using System;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace BadScoutWatcher
{
    // Reads the Photon player-property keys a mod DLL uses, as data only: the DLL is parsed with Mono.Cecil (the reader BepInEx ships)
    // and never loaded or run. It lives in its own class so that, if Mono.Cecil were ever missing, only this scan fails.
    //
    // A key is a string constant used with a Photon Hashtable (or a Dictionary<object, object>, which is what a Hashtable call is compiled to
    // in many mods): set (set_Item / Add) or read (get_Item / ContainsKey / TryGetValue / Remove). Two cases that a plain "last string before
    // the call" misses are handled:
    //   1. new Hashtable { [key] = "1.0.1" }: the last string is the value, so when a set has two string pieces the earlier one is the key.
    //   2. A helper such as Advertise(string propertyKey, ...) that sets the key it is given: the helper is found by the Hashtable call that
    //      uses its parameter, and the constant passed at every call of the helper is then a key too (this is how ILRepack-merged mods work).
    internal static class ModKeyScanner
    {
        private const int Window = 8;

        private static readonly HashSet<string> SetNames = new HashSet<string> { "set_Item", "Add" };
        private static readonly HashSet<string> LookupNames = new HashSet<string> { "get_Item", "ContainsKey", "TryGetValue", "Remove" };

        internal static List<string> ReadPropertyKeys(string dllPath)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            ModuleDefinition module = ModuleDefinition.ReadModule(dllPath, new ReaderParameters { InMemory = true, ReadSymbols = false });
            try
            {
                var methods = new List<MethodDefinition>();
                foreach (TypeDefinition type in module.GetTypes())
                    foreach (MethodDefinition method in type.Methods)
                        if (method.HasBody) methods.Add(method);

                // helper method (full name) -> position of its string parameter that is used as a Photon key
                var forwarders = new Dictionary<string, int>(StringComparer.Ordinal);

                foreach (MethodDefinition method in methods)
                {
                    IList<Instruction> code = method.Body.Instructions;
                    for (int i = 0; i < code.Count; i++)
                    {
                        if (!(IsCall(code[i]) && code[i].Operand is MethodReference call) || !IsPhotonTable(call)) continue;
                        bool isSet = SetNames.Contains(call.Name);
                        if (!isSet && !LookupNames.Contains(call.Name)) continue;

                        // The pieces that could be the key or the value, in order: string constants and string parameters.
                        var pieces = new List<int>();
                        for (int k = Math.Max(0, i - Window); k < i; k++)
                            if (code[k].OpCode == OpCodes.Ldstr || StringParameterPosition(method, code[k]) >= 0) pieces.Add(k);
                        if (pieces.Count == 0) continue;

                        int keyAt = pieces[pieces.Count - 1];
                        if (isSet && pieces.Count >= 2 && pieces[pieces.Count - 1] == i - 1) keyAt = pieces[pieces.Count - 2];

                        if (code[keyAt].OpCode == OpCodes.Ldstr)
                        {
                            if (code[keyAt].Operand is string text && IsGoodKey(text)) keys.Add(text);
                        }
                        else
                        {
                            int position = StringParameterPosition(method, code[keyAt]);
                            if (position >= 0 && !forwarders.ContainsKey(method.FullName)) forwarders[method.FullName] = position;
                        }
                    }
                }

                if (forwarders.Count > 0)
                {
                    foreach (MethodDefinition method in methods)
                    {
                        IList<Instruction> code = method.Body.Instructions;
                        for (int i = 0; i < code.Count; i++)
                        {
                            if (!(IsCall(code[i]) || code[i].OpCode == OpCodes.Newobj) || !(code[i].Operand is MethodReference target)) continue;
                            if (!forwarders.TryGetValue(target.FullName, out int position)) continue;

                            // The string constants pushed for this call: back to the previous call or jump.
                            var strings = new List<string>();
                            for (int k = i - 1; k >= 0 && i - k <= 12; k--)
                            {
                                OpCode op = code[k].OpCode;
                                if (op.FlowControl == FlowControl.Call || op.FlowControl == FlowControl.Branch || op.FlowControl == FlowControl.Cond_Branch ||
                                    op.FlowControl == FlowControl.Return || op.FlowControl == FlowControl.Throw) break;
                                if (op == OpCodes.Ldstr && code[k].Operand is string text) strings.Insert(0, text);
                            }
                            if (position < strings.Count && IsGoodKey(strings[position])) keys.Add(strings[position]);
                        }
                    }
                }
            }
            finally { module.Dispose(); }
            var list = new List<string>(keys);
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        private static bool IsCall(Instruction instruction) => instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt;

        // ExitGames.Client.Photon.Hashtable, or Dictionary<object, object> (what a call on a Hashtable is often compiled to).
        private static bool IsPhotonTable(MethodReference call)
        {
            TypeReference? type = call.DeclaringType;
            if (type == null) return false;
            if (type.Name == "Hashtable" && (type.Namespace ?? string.Empty).StartsWith("ExitGames", StringComparison.Ordinal)) return true;
            if (type is GenericInstanceType generic && generic.ElementType.Name == "Dictionary`2" && generic.GenericArguments.Count == 2 &&
                generic.GenericArguments[0].FullName == "System.Object" && generic.GenericArguments[1].FullName == "System.Object") return true;
            return false;
        }

        // The position (without "this") of the string parameter that this ldarg loads, or -1.
        private static int StringParameterPosition(MethodDefinition method, Instruction instruction)
        {
            int index;
            OpCode op = instruction.OpCode;
            if (op == OpCodes.Ldarg_0) index = 0;
            else if (op == OpCodes.Ldarg_1) index = 1;
            else if (op == OpCodes.Ldarg_2) index = 2;
            else if (op == OpCodes.Ldarg_3) index = 3;
            else if ((op == OpCodes.Ldarg || op == OpCodes.Ldarg_S) && instruction.Operand is ParameterDefinition parameter)
                index = parameter.Index + (method.HasThis ? 1 : 0);
            else return -1;
            int position = index - (method.HasThis ? 1 : 0);
            if (position < 0 || position >= method.Parameters.Count) return -1;
            return method.Parameters[position].ParameterType.FullName == "System.String" ? position : -1;
        }

        private static bool IsGoodKey(string? text)
        {
            if (string.IsNullOrEmpty(text) || text!.Length > 64) return false;
            bool anyVisible = false;
            foreach (char ch in text)
            {
                if (char.IsControl(ch)) return false;
                if (!char.IsWhiteSpace(ch)) anyVisible = true;
            }
            return anyVisible;
        }
    }
}
