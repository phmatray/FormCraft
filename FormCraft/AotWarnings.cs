namespace FormCraft;

/// <summary>
/// The texts behind this library's trimming and AOT annotations (ADR 0040), linked into both adapters.
/// </summary>
/// <remarks>
/// FormCraft closes generic components over a field's runtime type and reads models by reflection.
/// That cannot be made statically analyzable, so the public entry points say so with
/// <c>[RequiresUnreferencedCode]</c> / <c>[RequiresDynamicCode]</c>, and the code behind them carries a
/// suppression justified by <see cref="WarnedAtRegistration"/>. Only use that justification for code an
/// application cannot reach without having called one of the annotated registration methods.
/// </remarks>
internal static class AotWarnings
{
    internal const string Rendering =
        "FormCraft renders each field by closing a generic component over its runtime type, and reads the model by reflection. Members can be trimmed and native code can be missing.";

    internal const string ModelReflection =
        "FormCraft looks up the model's properties by name, so trimming can remove them.";

    internal const string WarnedAtRegistration =
        "Reached through AddFormCraft(), AddFormCraftLov() or an adapter's registration method, which carry RequiresUnreferencedCode and RequiresDynamicCode.";
}
