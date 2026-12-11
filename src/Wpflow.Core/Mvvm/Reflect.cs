using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;

namespace Wpflow.Core;

/// <summary>Reads/writes properties by name, with numeric conversions; the <see cref="PropertyInfo" /> instances are cached per type.</summary>
internal static class Reflect
{
    private static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> Cache = new();

    private static PropertyInfo? Find(object target, string name) =>
        Cache.GetOrAdd((target.GetType(), name), static k =>
            k.Item1.GetProperty(k.Item2, BindingFlags.Public | BindingFlags.Instance) is { } p &&
            p.GetIndexParameters().Length == 0
                ? p
                : null);

    /// <summary>A numeric type (what X, Y or a size may be declared as).</summary>
    public static bool IsNumber(Type t) =>
        t == typeof(double) || t == typeof(float) || t == typeof(int) || t == typeof(long) || t == typeof(decimal) || t == typeof(short)
        || t == typeof(byte) || t == typeof(uint) || t == typeof(ulong) || t == typeof(ushort) || t == typeof(sbyte);

    /// <summary>The declared type of a property, or <c>null</c> if the object has no such property.</summary>
    public static Type? TypeOf(object target, string name) => Find(target, name)?.PropertyType;

    public static object? Get(object target, string? name) =>
        name == null ? null : Find(target, name)?.GetValue(target);

    public static double? Double(object target, string? name) => Get(target, name) switch
    {
        null => null,
        double d => double.IsNaN(d) ? null : d,
        IConvertible c => ToDouble(c),
        _ => null
    };

    /// <summary>The value as a number, or <c>null</c> if it is not one (or is NaN).</summary>
    public static double? ToDouble(IConvertible c)
    {
        try
        {
            var d = c.ToDouble(CultureInfo.InvariantCulture);
            return double.IsNaN(d) ? null : d;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static bool? Bool(object target, string? name) => Get(target, name) switch
    {
        bool b => b,
        _ => null
    };

    public static string? Text(object target, string? name) => Get(target, name)?.ToString();

    /// <summary>
    ///     A position read from a point value: an <see cref="XYPosition" />, or any type with numeric <c>X</c> and <c>Y</c>
    ///     (properties or fields: <c>System.Windows.Point</c>, <c>System.Drawing.PointF</c>, <c>Vector2</c>…); <c>null</c> otherwise.
    /// </summary>
    public static XYPosition? ToPosition(object? raw) => raw switch
    {
        null => null,
        XYPosition p => p,
        _ => PointShape.Of(raw.GetType()) is { } shape ? new XYPosition(shape.X(raw), shape.Y(raw)) : null
    };

    /// <summary>How a point type is read (<c>X</c>, <c>Y</c>) and made from two numbers. Cached per type; <c>null</c> for a type that is not a point.</summary>
    internal sealed class PointShape
    {
        private static readonly ConcurrentDictionary<Type, PointShape?> Shapes = new();

        private PointShape(Func<object, double> x, Func<object, double> y, Func<double, double, object>? make)
        {
            X = x;
            Y = y;
            Make = make;
        }

        public Func<object, double> X { get; }
        public Func<object, double> Y { get; }

        /// <summary>Makes a value of the type from X and Y; <c>null</c> when the type cannot be built (read only).</summary>
        public Func<double, double, object>? Make { get; }

        public static PointShape? Of(Type type) => Shapes.GetOrAdd(type, Build);

        private static PointShape? Build(Type type)
        {
            if (Member(type, "X") is not { } x || Member(type, "Y") is not { } y) return null;
            return new PointShape(o => ToNumber(x.Get(o)), o => ToNumber(y.Get(o)), Maker(type, x, y));
        }

        private static double ToNumber(object? value) => Convert.ToDouble(value, CultureInfo.InvariantCulture);

        private sealed record Accessor(Type Type, Func<object, object?> Get, Action<object, object?>? Set);

        private static Accessor? Member(Type type, string name)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            if (type.GetProperty(name, flags) is { CanRead: true } p && p.GetIndexParameters().Length == 0 && IsNumber(p.PropertyType))
                return new Accessor(p.PropertyType, p.GetValue, p.CanWrite ? p.SetValue : null);
            if (type.GetField(name, flags) is { } f && IsNumber(f.FieldType))
                return new Accessor(f.FieldType, f.GetValue, f.IsInitOnly ? null : f.SetValue);
            return null;
        }

        private static Func<double, double, object>? Maker(Type type, Accessor x, Accessor y)
        {
            // A constructor (x, y), as for Point, PointF, Vector2 or a record.
            foreach (var ctor in type.GetConstructors())
            {
                var parameters = ctor.GetParameters();
                if (parameters.Length != 2 || !IsNumber(parameters[0].ParameterType) || !IsNumber(parameters[1].ParameterType)) continue;
                Type tx = parameters[0].ParameterType, ty = parameters[1].ParameterType;
                return (vx, vy) => ctor.Invoke([Convert.ChangeType(vx, tx, CultureInfo.InvariantCulture),
                    Convert.ChangeType(vy, ty, CultureInfo.InvariantCulture)]);
            }

            // Otherwise an empty value whose X and Y are written.
            if (x.Set is not { } setX || y.Set is not { } setY) return null;
            if (!type.IsValueType && type.GetConstructor(Type.EmptyTypes) == null) return null;
            return (vx, vy) =>
            {
                var made = Activator.CreateInstance(type)!; // boxed for a struct: the writes below change that box
                setX(made, Convert.ChangeType(vx, x.Type, CultureInfo.InvariantCulture));
                setY(made, Convert.ChangeType(vy, y.Type, CultureInfo.InvariantCulture));
                return made;
            };
        }
    }

    /// <summary>Writes the value (converted to the type of the property); does not touch the property if it already has this value.</summary>
    public static void Set(object target, string? name, object? value)
    {
        if (name == null || Find(target, name) is not { CanWrite: true } property) return;
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        object? converted;
        try
        {
            converted = value switch
            {
                null => null,
                _ when type == typeof(string) => value.ToString(),
                _ when type.IsInstanceOfType(value) => value,
                XYPosition xy => PointShape.Of(type)?.Make?.Invoke(xy.X, xy.Y) ?? throw new InvalidCastException(),
                _ => Convert.ChangeType(value, type, CultureInfo.InvariantCulture)
            };
        }
        catch (Exception e) when (e is InvalidCastException or FormatException or OverflowException)
        {
            return; // type cannot be converted: the ViewModel keeps its value
        }

        if (converted == null && property.PropertyType.IsValueType && Nullable.GetUnderlyingType(property.PropertyType) == null)
        {
            if (property.PropertyType != typeof(double)) return;
            converted = double.NaN; // an automatic size, for a non-nullable double
        }

        if (Equals(property.GetValue(target), converted)) return;
        property.SetValue(target, converted);
    }
}
