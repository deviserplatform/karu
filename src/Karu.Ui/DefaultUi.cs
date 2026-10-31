using Karu.Metamodel;
using Karu.Metamodel.Ui;

namespace Karu.Ui;

/// <summary>The computed default UI (list, create and detail pages per entity, one navigation group per feature): the
/// effective UI without any UI overrides. Pure, no I/O.</summary>
public static class DefaultUi
{
    public static UiMetadata Compute(AppModel model) => EffectiveUi.Compute(model, UiOverrides.Empty);
}
