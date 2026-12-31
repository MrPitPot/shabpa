namespace Shabpa.Core;

/// <summary>Presentation-only independent drawer state. Expanding a section never changes enabled modules or opens a page.</summary>
public sealed class FeatureNavigationState
{
    private readonly HashSet<string> _expandedContexts = new(StringComparer.Ordinal);

    public bool IsExpanded(string context) => _expandedContexts.Contains(context);

    public bool Toggle(string context, Func<string, bool> disabled)
    {
        if (context == "start" || !FeatureCatalog.VisibleContexts(disabled).Any(c => c.Key == context))
            return false;
        if (!_expandedContexts.Remove(context)) _expandedContexts.Add(context);
        return true;
    }

    public bool Reveal(string route, Func<string, bool> disabled)
    {
        var key = FeatureCatalog.Root(route);
        var context = FeatureCatalog.All.FirstOrDefault(c => c.Modules.Any(m => m.Key == key));
        if (context is null || context.Key == "start" || !FeatureCatalog.Available(route, disabled))
            return false;
        return _expandedContexts.Add(context.Key);
    }

    public void Reconcile(Func<string, bool> disabled)
    {
        _expandedContexts.RemoveWhere(key => !FeatureCatalog.VisibleContexts(disabled).Any(c => c.Key == key));
    }

    public bool IsVisible(FeatureContext context, FeatureModule module, Func<string, bool> disabled) =>
        FeatureCatalog.Available(module.Key, disabled) && (context.Key == "start" || IsExpanded(context.Key));

    // Keyboard shortcuts stay stable regardless of whether a category happens to be collapsed.
    public static IEnumerable<string> EnabledKeys(Func<string, bool> disabled) =>
        FeatureCatalog.Modules.Where(m => FeatureCatalog.Available(m.Key, disabled)).Select(m => m.Key);
}
