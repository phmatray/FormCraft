using System.Diagnostics.CodeAnalysis;
using MudBlazor;

namespace FormCraft.ForMudBlazor;

/// <summary>
/// MudBlazor implementation of the LOV (List of Values) field component.
/// Displays a text field with a lookup button that opens a modal table for selection.
/// </summary>
/// <typeparam name="TModel">The model type.</typeparam>
/// <typeparam name="TValue">
/// The field's bound value type: the key itself for <c>AsLov</c>, <c>IEnumerable&lt;TKey&gt;</c> for
/// <c>AsMultiSelectLov</c> (#480).
/// </typeparam>
/// <typeparam name="TKey">The per-item key type produced by the LOV configuration's value selector.</typeparam>
/// <typeparam name="TItem">The type of items in the LOV.</typeparam>
public partial class MudBlazorLovFieldComponent<TModel, TValue, TKey, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TItem>
{
    private ILovDataProvider<TItem>? _dataProvider;
    private readonly List<TItem> _selectedItems = [];
    private bool _isLoading;

    /// <summary>
    /// Gets the LOV configuration.
    /// </summary>
    protected ILovConfiguration<TItem, TKey>? LovConfig { get; private set; }

    /// <summary>
    /// Suppresses the ShrinkLabel diagnostic (#181) for LOV fields.
    /// </summary>
    /// <remarks>
    /// This component always renders a non-empty placeholder — the caller's, else
    /// "Click to select..." — and MudBlazor pins the label whenever a placeholder is present.
    /// A LOV label therefore can never float, whatever <c>ShrinkLabel</c> says, so the warning
    /// would be unactionable: there is no configuration change that would satisfy it. Silence
    /// here is deliberate, and asserted by ShrinkLabelDiagnosticsTests.
    /// </remarks>
    protected override bool SuppressShrinkLabelDiagnostic => true;

    /// <summary>
    /// Gets whether multiple selection is enabled.
    /// </summary>
    protected bool IsMultiSelect => LovConfig?.SelectionMode == LovSelectionMode.Multiple;

    /// <summary>
    /// Gets the list of selected items.
    /// </summary>
    protected IReadOnlyList<TItem> SelectedItems => _selectedItems;

    /// <summary>
    /// Gets the display text for the field.
    /// </summary>
    protected string? DisplayText { get; private set; }

    /// <summary>
    /// Gets the CSS class for the field.
    /// </summary>
    protected string? CssClass => Context.Field.CssClass;

    /// <summary>
    /// Gets the adornment icon based on current state.
    /// </summary>
    protected string AdornmentIcon
    {
        get
        {
            if (_isLoading)
            {
                return Icons.Material.Filled.HourglassEmpty;
            }

            if (CurrentValue != null && !IsMultiSelect)
            {
                return Icons.Material.Filled.Clear;
            }

            return Icons.Material.Filled.Search;
        }
    }

    /// <inheritdoc />
    /// <inheritdoc />
    /// <remarks>
    /// Moved off <c>OnInitialized</c> so a component instance handed a different field re-reads it
    /// rather than rendering the previous field's settings (#298). The data provider is rebuilt with
    /// it: it is derived from the configuration, so keeping the old one would have the field querying
    /// the previous field's source.
    /// </remarks>
    protected override void OnFieldConfigurationChanged()
    {
        base.OnFieldConfigurationChanged();

        // Cleared before anything is rebuilt. These are DERIVED from the configuration — items drawn
        // from its data source, display text produced by its DisplaySelector — so carrying them into
        // a new field means showing a selection that belongs to a field no longer on screen, and
        // handing the same stale list to the picker dialog as its pre-selection. The reload-not-patch
        // rule applies to state derived from the configuration, not only to the properties (#298).
        _selectedItems.Clear();
        DisplayText = null;
        _isLoading = false;

        LovConfig = GetAttribute<ILovConfiguration<TItem, TKey>>("LovConfiguration");

        if (LovConfig == null)
        {
            throw new InvalidOperationException(
                "LovConfiguration is required. Use .AsLov() extension method to configure the field.");
        }

        // Create data provider
        InitializeDataProvider();

        // Update display text based on current value
        UpdateDisplayText();
    }

    private void InitializeDataProvider()
    {
        if (LovConfig == null)
        {
            return;
        }

        if (ServiceProvider.GetService(typeof(ILovDataProviderFactory)) is ILovDataProviderFactory factory)
        {
            _dataProvider = factory.Create<TItem, TKey>(LovConfig);
        }
        else if (LovConfig.DataProvider != null)
        {
            _dataProvider = new LambdaLovDataProvider<TItem>(LovConfig.DataProvider, null);
        }
    }

    private void UpdateDisplayText()
    {
        if (CurrentValue == null || EqualityComparer<TValue>.Default.Equals(CurrentValue, default))
        {
            DisplayText = null;
            return;
        }

        if (IsMultiSelect)
        {
            DisplayText = _selectedItems.Count > 0
                ? $"{_selectedItems.Count} item(s) selected"
                : null;
        }
        else if (_selectedItems.Count > 0)
        {
            DisplayText = GetItemDisplayText(_selectedItems[0]);
        }
        else
        {
            // Try to get display text from cached value or show the value itself
            DisplayText = CurrentValue?.ToString();
        }
    }

    /// <summary>
    /// Gets the display text for an item.
    /// </summary>
    protected string GetItemDisplayText(TItem item)
    {
        return LovConfig?.DisplaySelector(item) ?? item?.ToString() ?? string.Empty;
    }

    /// <summary>
    /// Handles the adornment button click.
    /// </summary>
    private async Task HandleAdornmentClick()
    {
        if (IsDisabled || IsReadOnly)
        {
            return;
        }

        // If there's a value and it's single select, clear it
        if (CurrentValue != null && !IsMultiSelect)
        {
            await ClearSelection();
            return;
        }

        await OpenLovDialog();
    }

    /// <summary>
    /// Opens the LOV selection dialog.
    /// </summary>
    private async Task OpenLovDialog()
    {
        if (LovConfig == null || _dataProvider == null)
        {
            return;
        }

        _isLoading = true;
        StateHasChanged();

        try
        {
            var parameters = new DialogParameters<LovSelectionDialog<TItem, TKey>>
            {
                { x => x.LovConfig, LovConfig },
                { x => x.DataProvider, _dataProvider },
                { x => x.SelectedItems, _selectedItems.ToList() },
                { x => x.ServiceProvider, ServiceProvider }
            };

            var options = new DialogOptions
            {
                MaxWidth = ConvertModalSize(LovConfig.ModalOptions.Size),
                FullWidth = true,
                CloseButton = true,
                CloseOnEscapeKey = LovConfig.ModalOptions.CloseOnEscapeKey,
                BackdropClick = LovConfig.ModalOptions.CloseOnBackdropClick
            };

            var dialog = await DialogService.ShowAsync<LovSelectionDialog<TItem, TKey>>(
                LovConfig.ModalOptions.Title,
                parameters,
                options);

            var result = await dialog.Result;

            if (result is { Canceled: false, Data: LovSelectionResult<TItem> selectionResult })
            {
                await ApplySelection(selectionResult.SelectedItems);
            }
        }
        finally
        {
            _isLoading = false;
            StateHasChanged();
        }
    }

    /// <summary>
    /// Applies the selection from the dialog.
    /// </summary>
    private async Task ApplySelection(List<TItem> items)
    {
        _selectedItems.Clear();
        _selectedItems.AddRange(items);

        if (LovConfig == null)
        {
            return;
        }

        if (IsMultiSelect)
        {
            // TValue is the field's bound IEnumerable<TKey> (AsMultiSelectLov), which List<TKey> satisfies.
            var values = items.Select(LovConfig.ValueSelector).ToList();
            var typedValues = (TValue)(object)values;
            SetValueWithoutNotification(typedValues);
            await NotifyValueChangedAsync(typedValues);
        }
        else
        {
            var item = items.FirstOrDefault();
            if (item != null)
            {
                // Single-select binds the key itself, so TValue is TKey (or its nullable form).
                var value = (TValue)(object)LovConfig.ValueSelector(item)!;
                // Update our own state first so the display text and the
                // adornment reflect the selection immediately
                SetValueWithoutNotification(value);
                await NotifyValueChangedAsync(value);

                // Apply field mappings
                await ApplyFieldMappings(item);
            }
            else
            {
                SetValueWithoutNotification(default);
                await NotifyValueChangedAsync(default);
            }
        }

        UpdateDisplayText();
    }

    /// <summary>
    /// Applies field mappings from the selected item to the model.
    /// </summary>
    private async Task ApplyFieldMappings(TItem item)
    {
        if (LovConfig == null || Context.Model == null)
        {
            return;
        }

        // Apply each mapping directly
        foreach (var mapping in LovConfig.FieldMappings)
        {
            if (mapping is IAsyncLovFieldMapping asyncMapping)
            {
                await asyncMapping.ApplyAsync(item!, Context.Model, ServiceProvider);
            }
            else
            {
                mapping.Apply(item!, Context.Model);
            }
        }

        // Trigger dependency changed to update related fields
        await Context.OnDependencyChanged.InvokeAsync();
    }

    /// <summary>
    /// Clears the current selection.
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = AotWarnings.WarnedAtRegistration)]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = AotWarnings.WarnedAtRegistration)]
    private async Task ClearSelection()
    {
        _selectedItems.Clear();
        DisplayText = null;
        SetValueWithoutNotification(default);
        await NotifyValueChangedAsync(default);

        // Clear mapped fields by setting them to default values
        if (LovConfig != null && Context.Model != null)
        {
            var modelType = Context.Model.GetType();
            foreach (var mapping in LovConfig.FieldMappings)
            {
                var property = modelType.GetProperty(mapping.TargetProperty);
                if (property?.CanWrite == true)
                {
                    var defaultValue = property.PropertyType.IsValueType
                        ? Activator.CreateInstance(property.PropertyType)
                        : null;
                    property.SetValue(Context.Model, defaultValue);
                }
            }
        }
    }

    /// <summary>
    /// Handles chip close (removing an item from multi-select).
    /// </summary>
    private async Task HandleChipClose(MudChip<TItem> chip)
    {
        if (chip.Value != null)
        {
            _selectedItems.Remove(chip.Value);
            // A copy: ApplySelection clears _selectedItems before re-adding `items`, so passing the
            // live list would empty the whole selection instead of removing one chip (#475).
            await ApplySelection(_selectedItems.ToList());
        }
    }

    /// <summary>
    /// Converts LOV modal size to MudBlazor MaxWidth.
    /// </summary>
    private static MaxWidth ConvertModalSize(LovModalSize size)
    {
        return size switch
        {
            LovModalSize.Small => MaxWidth.Small,
            LovModalSize.Medium => MaxWidth.Medium,
            LovModalSize.Large => MaxWidth.Large,
            LovModalSize.ExtraLarge => MaxWidth.ExtraLarge,
            LovModalSize.Fullscreen => MaxWidth.ExtraExtraLarge,
            _ => MaxWidth.Large
        };
    }
}

/// <summary>
/// Result from the LOV selection dialog.
/// </summary>
/// <typeparam name="TItem">The type of items.</typeparam>
public class LovSelectionResult<TItem>
{
    /// <summary>
    /// Gets or sets the list of selected items.
    /// </summary>
    public List<TItem> SelectedItems { get; set; } = [];
}
