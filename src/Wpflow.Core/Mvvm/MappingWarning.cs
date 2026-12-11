namespace Wpflow.Core;

/// <summary>
///     A property named by a <c>NodeMapping</c> or <c>EdgeMapping</c> that a ViewModel type does not have, or whose type the
///     view cannot use: the view ignores it. Reported once per ViewModel type and property, through the error event of the
///     view (code <c>mapping</c>) and the trace output (<see cref="System.Diagnostics.Trace" />), as WPF reports binding errors.
/// </summary>
/// <param name="ModelType">The type of the ViewModel.</param>
/// <param name="Path">The name given by the mapping.</param>
/// <param name="Message">What is wrong, in English.</param>
public sealed record MappingWarning(Type ModelType, string Path, string Message);
