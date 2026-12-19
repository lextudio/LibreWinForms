// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
#nullable disable

using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace System.Windows.Forms
{
    /// <summary>
    /// Carries calls between an application and the scripts of a page as JSON, for the WebBrowser outside Windows. Values are strings, numbers,
    /// booleans and null. What COM does on Windows sets the rules: whole numbers arrive as Int32, undefined as null and null as DBNull; names of
    /// members are not case-sensitive, and arguments are converted to the types of the parameters.
    /// </summary>
    internal static class WebScript
    {
        /// <summary>The text of a prompt() that is a call of <see cref="DocumentScript"/>. A page waits for nothing else but the script dialogs.</summary>
        internal const string CallMarker = "LibreWinForms.window.external";

        /// <summary>Makes window.external the object for scripting.</summary>
        internal const string DocumentScript = $$"""
            (() => {
                const ask = window.prompt.bind(window);
                const call = (kind, name, values) => {
                    const answer = ask("{{CallMarker}}", JSON.stringify([kind, name, ...values.map(pack)]));
                    if (answer === null) return ["u"];
                    const result = JSON.parse(answer);
                    if (result[0] === "e") throw new Error(result[1]);
                    return result;
                };
                const pack = value => {
                    switch (typeof value) {
                        case "undefined": return ["u"];
                        case "string": return ["s", value];
                        case "boolean": return ["b", value];
                        case "number": return ["n", String(value)];
                    }
                    if (value === null) return ["l"];
                    throw new TypeError("Only strings, numbers, booleans and null can be passed to the application.");
                };
                const unpack = value => value[0] === "u" ? undefined : value[0] === "l" ? null : value[0] === "n" ? Number(value[1]) : value[1];
                const external = new Proxy({}, {
                    get: (target, name) => {
                        if (typeof name !== "string") return undefined;
                        const member = call("get", name, []);
                        return member[0] === "f" ? (...values) => unpack(call("call", name, values)) : unpack(member);
                    },
                    set: (target, name, value) => { call("set", name, [value]); return true; },
                    has: (target, name) => typeof name === "string" && call("has", name, [])[1] === true
                });
                Object.defineProperty(window, "external", { value: external, configurable: true });
            })();
            """;

        /// <summary>
        /// Gives the elements of a document numbers, by which <see cref="HtmlElement"/> names them, and posts the
        /// events that the application listens to. -1 is the document and -2 the window.
        /// </summary>
        internal const string PageScript = """
            (() => {
                const elements = new Map(), numbers = new WeakMap(), listeners = new Map();
                let next = 1;
                const id = element => {
                    if (element === null || element === undefined) return 0;
                    let number = numbers.get(element);
                    if (!number) { number = next++; numbers.set(element, number); elements.set(number, element); }
                    return number;
                };
                const el = number => {
                    const element = number === -1 ? document : number === -2 ? window : elements.get(number);
                    if (!element) throw new Error("The element is gone.");
                    return element;
                };
                const post = (number, type) => event => window.chrome.webview.postMessage({
                    lwf: "event", target: number, type,
                    alt: !!event.altKey, ctrl: !!event.ctrlKey, shift: !!event.shiftKey, key: event.keyCode | 0, buttons: event.buttons | 0,
                    cx: event.clientX | 0, cy: event.clientY | 0, ox: event.offsetX | 0, oy: event.offsetY | 0, sx: event.screenX | 0, sy: event.screenY | 0,
                    from: id(event.fromElement), to: id(event.toElement),
                    message: String(event.message || ""), file: String(event.filename || ""), line: event.lineno | 0
                });
                const lwf = {
                    id, el,
                    ids: list => Array.from(list || [], id),
                    on: (number, type) => {
                        const key = number + ":" + type;
                        if (!listeners.has(key)) { listeners.set(key, post(number, type)); el(number).addEventListener(type, listeners.get(key)); }
                    },
                    off: (number, type) => {
                        const key = number + ":" + type;
                        if (listeners.has(key)) { el(number).removeEventListener(type, listeners.get(key)); listeners.delete(key); }
                    },
                    menu: true,
                    // Scroll bars go by hiding what overflows; what the page had set comes back with them.
                    scroll: enabled => {
                        const style = document.documentElement.style;
                        if (!enabled) {
                            if (lwf.overflow === undefined) lwf.overflow = style.overflow;
                            style.overflow = "hidden";
                        } else if (lwf.overflow !== undefined) {
                            style.overflow = lwf.overflow;
                            lwf.overflow = undefined;
                        }
                    }
                };
                Object.defineProperty(window, "__lwf", { value: lwf });
                window.addEventListener("contextmenu", event => { if (!lwf.menu) event.preventDefault(); }, true);
            })();
            """;

        /// <summary>A text as a script writes it.</summary>
        internal static string Quote(string text)
        {
            text ??= string.Empty;
            try
            {
                return "\"" + JsonEncodedText.Encode(text) + "\"";
            }
            catch (ArgumentException)
            {
                // Half of a surrogate pair: what no encoding can write becomes the replacement character.
                return "\"" + JsonEncodedText.Encode(Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text))) + "\"";
            }
        }

        /// <summary>A script with numbers in it: a script reads them only as the invariant culture writes them.</summary>
        internal static string Js(FormattableString script) => FormattableString.Invariant(script);

        /// <summary>A script that calls a function of the page and gives its value as JSON.</summary>
        internal static string GetInvocation(string name, object[] arguments, string target = "window")
        {
            string call = Write(writer =>
            {
                writer.WriteStringValue(name);
                foreach (object argument in arguments ?? [])
                {
                    if (!TryWriteValue(writer, argument))
                    {
                        throw new ArgumentException($"A {argument.GetType()} cannot be passed to a script. Pass strings, numbers, booleans or null.", nameof(arguments));
                    }
                }
            });

            return $$"""
                (([name, ...values]) => {
                    const target = {{target}};
                    const unpack = value => value[0] === "u" ? undefined : value[0] === "l" ? null : value[0] === "n" ? Number(value[1]) : value[1];
                    try {
                        if (typeof target[name] !== "function") return JSON.stringify(["m"]);
                        const value = target[name](...values.map(unpack));
                        if (value === null) return JSON.stringify(["l"]);
                        switch (typeof value) {
                            case "undefined": return JSON.stringify(["u"]);
                            case "string": return JSON.stringify(["s", value]);
                            case "boolean": return JSON.stringify(["b", value]);
                            case "number": return JSON.stringify(["n", String(value)]);
                        }
                        return JSON.stringify(["o"]);
                    } catch (error) {
                        return JSON.stringify(["e", String(error)]);
                    }
                })({{call}})
                """;
        }

        /// <summary>The value that the script of <see cref="GetInvocation"/> has returned; null when it gives none.</summary>
        internal static object GetResult(string answer)
        {
            try
            {
                return ReadResult(answer);
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or IndexOutOfRangeException)
            {
                // Half of a surrogate pair, or an answer that a page's own JSON.stringify has spoiled.
                return null;
            }
        }

        private static object ReadResult(string answer)
        {
            using JsonDocument document = JsonDocument.Parse(answer);
            JsonElement value = document.RootElement;
            switch (value[0].GetString())
            {
                case "m" or "e" or "o":
                    // No such function, a script that failed, or an object: Windows Forms gives null for all of them.
                    return null;
                default:
                    return ReadValue(value);
            }
        }

        /// <summary>Answers a call of <see cref="DocumentScript"/>.</summary>
        internal static string Call(object target, string request)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(request);
                JsonElement call = document.RootElement;
                string kind = call[0].GetString(), name = call[1].GetString();
                var arguments = new object[call.GetArrayLength() - 2];
                for (int i = 0; i < arguments.Length; i++)
                {
                    arguments[i] = ReadValue(call[i + 2]);
                }

                MemberInfo[] members = target is null ? [] : target.GetType().GetMember(name, MemberTypes.Method | MemberTypes.Property | MemberTypes.Field,
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                members = Array.FindAll(members, static member => member.GetCustomAttribute<ComVisibleAttribute>() is not { Value: false });
                if (kind == "has")
                {
                    return Write(writer => WriteItems(writer, "b", members.Length != 0));
                }

                if (members.Length == 0)
                {
                    return kind == "get" ? Write(writer => writer.WriteStringValue("u")) : throw new MissingMemberException($"The application has no member {name}.");
                }

                if (kind == "get" && members[0] is MethodInfo)
                {
                    return Write(writer => writer.WriteStringValue("f"));
                }

                object result = null;
                switch (members[0])
                {
                    case PropertyInfo { GetMethod.IsPublic: true } property when kind == "get":
                        result = property.GetValue(target);
                        break;
                    case FieldInfo field when kind == "get":
                        result = field.GetValue(target);
                        break;
                    case PropertyInfo { SetMethod.IsPublic: true } property when kind == "set":
                        property.SetValue(target, ConvertTo(arguments[0], property.PropertyType));
                        break;
                    case FieldInfo field when kind == "set":
                        field.SetValue(target, ConvertTo(arguments[0], field.FieldType));
                        break;
                    case MethodInfo when kind == "call":
                        result = Invoke(target, name, members, arguments);
                        break;
                    default:
                        throw new MissingMemberException($"The member {name} cannot be used in this way.");
                }

                return Write(writer =>
                {
                    if (!TryWriteItems(writer, result))
                    {
                        throw new NotSupportedException($"A {result.GetType()} cannot be passed to a script.");
                    }
                });
            }
            catch (Exception e) when (!e.IsCriticalException())
            {
                // The script gets the error, as from a COM object.
                string message = (e is TargetInvocationException { InnerException: { } inner } ? inner : e).Message;
                return Write(writer => WriteItems(writer, "e", message));
            }
        }

        private static object Invoke(object target, string name, MemberInfo[] members, object[] arguments)
        {
            // Of the overloads that can take the arguments, the one that takes most of them as they are.
            (MethodInfo Method, object[] Values, int Exact) best = default;
            Exception error = null;
            foreach (MemberInfo member in members)
            {
                if (member is not MethodInfo { ContainsGenericParameters: false } method)
                {
                    continue;
                }

                ParameterInfo[] parameters = method.GetParameters();
                if (arguments.Length > parameters.Length || Array.Exists(parameters[arguments.Length..], static parameter => !parameter.IsOptional))
                {
                    continue;
                }

                int exact = 0;
                var values = new object[parameters.Length];
                try
                {
                    for (int i = 0; i < values.Length; i++)
                    {
                        values[i] = i < arguments.Length ? ConvertTo(arguments[i], parameters[i].ParameterType) : Type.Missing;
                        exact += i < arguments.Length && ReferenceEquals(values[i], arguments[i]) ? 1 : 0;
                    }
                }
                catch (Exception e) when (e is InvalidCastException or FormatException or OverflowException or ArgumentException)
                {
                    error = e; // another overload may take the arguments
                    continue;
                }

                if (best.Method is null || exact > best.Exact)
                {
                    best = (method, values, exact);
                }
            }

            return best.Method is not null
                ? best.Method.Invoke(target, BindingFlags.OptionalParamBinding, null, best.Values, CultureInfo.InvariantCulture)
                : throw error ?? new MissingMethodException($"The application has no method {name} for {arguments.Length} arguments.");
        }

        private static object ConvertTo(object value, Type type)
        {
            if (type.IsInstanceOfType(value))
            {
                return value;
            }

            Type underlying = Nullable.GetUnderlyingType(type);
            if (value is null or DBNull)
            {
                return type.IsValueType && underlying is null ? throw new InvalidCastException($"Null cannot be converted to {type}.") : null;
            }

            type = underlying ?? type;
            return type.IsEnum
                ? Enum.ToObject(type, Convert.ChangeType(value, Enum.GetUnderlyingType(type), CultureInfo.InvariantCulture))
                : Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
        }

        private static object ReadValue(JsonElement value)
        {
            switch (value[0].GetString())
            {
                case "s":
                    return value[1].GetString();
                case "b":
                    return value[1].GetBoolean();
                case "l":
                    return DBNull.Value;
                case "n":
                    string text = value[1].GetString();
                    double number = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
                    if (number is >= int.MinValue and <= int.MaxValue && number == Math.Truncate(number))
                    {
                        return (int)number;
                    }

                    return number;
                default:
                    return null;
            }
        }

        private static bool TryWriteValue(Utf8JsonWriter writer, object value)
        {
            writer.WriteStartArray();
            bool isWritten = TryWriteItems(writer, value);
            writer.WriteEndArray();
            return isWritten;
        }

        private static bool TryWriteItems(Utf8JsonWriter writer, object value)
        {
            switch (value)
            {
                case null:
                    writer.WriteStringValue("u");
                    return true;
                case DBNull:
                    writer.WriteStringValue("l");
                    return true;
                case bool flag:
                    WriteItems(writer, "b", flag);
                    return true;
                case string or char:
                    WriteItems(writer, "s", value.ToString());
                    return true;
                case Enum:
                    WriteItems(writer, "n", ((Enum)value).ToString("D"));
                    return true;
                case double or float or decimal or int or uint or long or ulong or short or ushort or byte or sbyte:
                    // The names that a script has for what is no number are the invariant ones.
                    WriteItems(writer, "n", ((IFormattable)value).ToString(value is double or float ? "R" : null, CultureInfo.InvariantCulture));
                    return true;
                default:
                    return false;
            }
        }

        private static void WriteItems(Utf8JsonWriter writer, string kind, object value)
        {
            writer.WriteStringValue(kind);
            if (value is bool flag)
            {
                writer.WriteBooleanValue(flag);
            }
            else
            {
                writer.WriteStringValue((string)value);
            }
        }

        // The default encoder escapes everything that has a meaning in a script or in HTML.
        private static string Write(Action<Utf8JsonWriter> writeItems)
        {
            using var content = new MemoryStream();
            using (var writer = new Utf8JsonWriter(content))
            {
                writer.WriteStartArray();
                writeItems(writer);
                writer.WriteEndArray();
            }

            return Encoding.UTF8.GetString(content.GetBuffer(), 0, (int)content.Length);
        }
    }
}
#endif
