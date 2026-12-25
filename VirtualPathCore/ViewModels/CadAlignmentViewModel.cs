using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Services;
using VirtualPathCore.Services.Cad;

namespace VirtualPathCore.ViewModels;

/// <summary>One entry of a row's model combo box: <c>ModelId == null</c> is the localized "Unmatched" option.</summary>
public sealed class CadAlignmentModelOption
{
    public string? ModelId { get; init; }
    public string Label { get; init; } = "";
    public bool IsUnmatched => string.IsNullOrEmpty(ModelId);
    public override string ToString() => Label;
}

/// <summary>
/// One placeholder row of the CAD alignment dialog: source block / component, auto-match result and
/// confidence, read-only CAD position / rotation, and the editable model selection (any library model
/// or "Unmatched").
/// </summary>
public partial class CadAlignmentRowViewModel : ObservableObject
{
    private readonly Action? _changed;

    public CadAlignmentRowViewModel(
        CadPlacementCandidate candidate,
        CadMatchResult match,
        EquipmentLibrary library,
        string unmatchedLabel,
        string autoLabel,
        string manualLabel,
        Action? changed = null)
    {
        Candidate = candidate ?? throw new ArgumentNullException(nameof(candidate));
        Match = match ?? throw new ArgumentNullException(nameof(match));
        _changed = changed;

        ModelOptions.Add(new CadAlignmentModelOption { ModelId = null, Label = unmatchedLabel });
        CadAlignmentModelOption? matchedOption = null;
        foreach (EquipmentModelDefinition model in (library?.Models ?? new List<EquipmentModelDefinition>()))
        {
            if (model == null || string.IsNullOrWhiteSpace(model.Id)) continue;
            var option = new CadAlignmentModelOption
            {
                ModelId = model.Id,
                Label = string.IsNullOrWhiteSpace(model.Name) ? model.Id : model.Name + " · " + model.Id
            };
            ModelOptions.Add(option);
            if (match.ModelId != null && string.Equals(model.Id, match.ModelId, StringComparison.Ordinal))
                matchedOption = option;
        }

        _autoLabel = autoLabel;
        _manualLabel = manualLabel;
        _selectedModelOption = matchedOption ?? ModelOptions[0];

        SourceDetail = BuildSourceDetail(candidate);
        PositionText = LocalizationText.Format("CadAlignPositionFormat", "X {0:0.#} · Y {1:0.#} · Z {2:0.#} mm",
            candidate.Position.X, candidate.Position.Y, candidate.Position.Z);
        RotationText = LocalizationText.Format("CadAlignRotationFormat", "{0:0.#}°", double.IsFinite(candidate.RotationDeg) ? candidate.RotationDeg : 0.0);
        KindLabel = candidate.Kind switch
        {
            CadPlacementCandidates.IfcComponentKind => LocalizationText.Get("CadAlignKindIfc", "IFC component"),
            CadPlacementCandidates.StepComponentKind => LocalizationText.Get("CadAlignKindStep", "STEP component"),
            _ => LocalizationText.Get("CadAlignKindDxf", "DXF block")
        };
    }

    private readonly string _autoLabel;
    private readonly string _manualLabel;

    public CadPlacementCandidate Candidate { get; }
    public CadMatchResult Match { get; }
    public ObservableCollection<CadAlignmentModelOption> ModelOptions { get; } = new();

    [ObservableProperty]
    private CadAlignmentModelOption? _selectedModelOption;

    public string SourceName => string.IsNullOrWhiteSpace(Candidate.SourceName) ? Candidate.NodeId : Candidate.SourceName;
    public string SourceDetail { get; }
    public string KindLabel { get; }
    public string PositionText { get; }
    public string RotationText { get; }
    public string ConfidenceText => CadPlacementMatcher.FormatConfidence(Match.Score);
    public double ConfidencePercent => Math.Round(Math.Clamp(Match.Score, 0.0, 1.0) * 100.0);
    public bool HasConfidence => Match.Score > 0.0;
    public string? SelectedModelId => SelectedModelOption?.ModelId;
    public bool IsMatched => SelectedModelOption?.ModelId != null;
    public bool IsAutoMatched => Match.IsMatched && string.Equals(SelectedModelOption?.ModelId, Match.ModelId, StringComparison.Ordinal);
    public bool IsManualOverride => IsMatched && !IsAutoMatched;
    public bool ShowUnmatchedBadge => !IsMatched;

    public string StatusText
    {
        get
        {
            if (IsMatched)
                return IsAutoMatched ? _autoLabel : _manualLabel;
            string reason = Match.Reason switch
            {
                CadMatchReasons.Ambiguous => LocalizationText.Get("CadAlignReasonAmbiguous", "ambiguous"),
                CadMatchReasons.BelowThreshold => LocalizationText.Get("CadAlignReasonBelowThreshold", "low score"),
                CadMatchReasons.NoTokens => LocalizationText.Get("CadAlignReasonNoTokens", "no type name"),
                CadMatchReasons.EmptyLibrary => LocalizationText.Get("CadAlignReasonEmptyLibrary", "empty library"),
                _ => ""
            };
            return string.IsNullOrEmpty(reason)
                ? LocalizationText.Get("CadAlignUnmatched", "Unmatched")
                : LocalizationText.Format("CadAlignUnmatchedReason", "Unmatched ({0})", reason);
        }
    }

    partial void OnSelectedModelOptionChanged(CadAlignmentModelOption? value)
    {
        OnPropertyChanged(nameof(SelectedModelId));
        OnPropertyChanged(nameof(IsMatched));
        OnPropertyChanged(nameof(IsAutoMatched));
        OnPropertyChanged(nameof(IsManualOverride));
        OnPropertyChanged(nameof(ShowUnmatchedBadge));
        OnPropertyChanged(nameof(StatusText));
        _changed?.Invoke();
    }

    /// <summary>Choose the option for <paramref name="modelId"/> (null selects "Unmatched"); returns false when the model is not offered.</summary>
    public bool SelectModel(string? modelId)
    {
        CadAlignmentModelOption? option = modelId == null
            ? ModelOptions.FirstOrDefault(o => o.IsUnmatched)
            : ModelOptions.FirstOrDefault(o => string.Equals(o.ModelId, modelId, StringComparison.Ordinal));
        if (option == null) return false;
        SelectedModelOption = option;
        return true;
    }

    private static string BuildSourceDetail(CadPlacementCandidate candidate)
    {
        string detail;
        if (candidate.IsBlock)
        {
            detail = LocalizationText.Format("CadAlignDetailBlock", "Layer {0}", string.IsNullOrWhiteSpace(candidate.Layer) ? "0" : candidate.Layer);
        }
        else
        {
            string kind = candidate.Kind == CadPlacementCandidates.IfcComponentKind ? "IFC" : "STEP";
            detail = string.IsNullOrWhiteSpace(candidate.ClassName)
                ? LocalizationText.Format("CadAlignDetailComponent", "{0} component", kind)
                : LocalizationText.Format("CadAlignDetailComponentClass", "{0} component · {1}", kind, candidate.ClassName);
        }

        List<string> attributes = candidate.Attributes
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Value))
            .Take(2)
            .Select(kv => $"{kv.Key}={kv.Value}")
            .ToList();
        if (attributes.Count > 0)
            detail += " · " + string.Join(", ", attributes);
        return detail;
    }
}

/// <summary>
/// UI-free view model for the M8 placeholder alignment step: lists every CAD placeholder with its
/// auto-matched equipment library model (or "Unmatched"), lets the user override each selection and
/// applies the matched placeholders as plant stations through the injected apply delegate.
/// </summary>
public partial class CadAlignmentViewModel : ViewModelBase
{
    private readonly Func<CadAlignmentViewModel, CadAlignmentApplyResult>? _apply;
    private string _statusText = "";
    private CadAlignmentApplyResult? _applyResult;

    public CadAlignmentViewModel(
        CadImportResult result,
        EquipmentLibrary library,
        Func<CadAlignmentViewModel, CadAlignmentApplyResult>? apply = null)
        : this(CadPlacementCandidates.FromImportResult(result), library, result?.InputPath, result?.Format, apply)
    {
    }

    public CadAlignmentViewModel(
        IEnumerable<CadPlacementCandidate> candidates,
        EquipmentLibrary library,
        string? sourcePath = null,
        string? sourceFormat = null,
        Func<CadAlignmentViewModel, CadAlignmentApplyResult>? apply = null)
    {
        _apply = apply;
        EquipmentLibrary effectiveLibrary = library ?? new EquipmentLibrary();

        string unmatched = LocalizationText.Get("CadAlignUnmatched", "Unmatched");
        string auto = LocalizationText.Get("CadAlignAutoMatched", "Auto-matched");
        string manual = LocalizationText.Get("CadAlignManual", "Manual");

        foreach (CadPlacementCandidate candidate in candidates ?? Array.Empty<CadPlacementCandidate>())
        {
            if (candidate == null) continue;
            CadMatchResult match = CadPlacementMatcher.Match(candidate.SourceName, effectiveLibrary, candidate.ClassName, candidate.Attributes);
            Rows.Add(new CadAlignmentRowViewModel(candidate, match, effectiveLibrary, unmatched, auto, manual, NotifyRowChanged));
        }

        string fileName = string.IsNullOrWhiteSpace(sourcePath) ? "" : Path.GetFileName(sourcePath);
        SourceLabel = string.IsNullOrWhiteSpace(fileName) ? LocalizationText.Get("CadAlignTitle", "Align CAD placeholders") : fileName;
        string formatLabel = string.IsNullOrWhiteSpace(sourceFormat) ? "" : sourceFormat!.ToUpperInvariant();
        SourceSummaryLine = string.IsNullOrWhiteSpace(formatLabel) ? SourceLabel : SourceLabel + " · " + formatLabel;
    }

    public ObservableCollection<CadAlignmentRowViewModel> Rows { get; } = new();

    public string SourceLabel { get; }
    public string SourceSummaryLine { get; }
    public bool HasRows => Rows.Count > 0;
    public bool HasNoRows => Rows.Count == 0;
    public int TotalCount => Rows.Count;
    public int MatchedCount => Rows.Count(r => r.IsMatched);
    public int UnmatchedCount => Rows.Count - MatchedCount;
    public int AutoMatchedCount => Rows.Count(r => r.IsAutoMatched);
    public bool CanApply => MatchedCount > 0;

    /// <summary>Fraction of rows auto-matched by the matcher (<c>0..1</c>).</summary>
    public double AutoMatchRate => Rows.Count == 0 ? 0.0 : Rows.Count(r => r.Match.IsMatched) / (double)Rows.Count;

    public string CountsText => LocalizationText.Format("CadAlignCounts", "{0} placeholder(s) · {1} matched · {2} unmatched", TotalCount, MatchedCount, UnmatchedCount);
    public string AutoMatchText => LocalizationText.Format("CadAlignAutoRate", "Auto-match: {0} of {1} ({2}%)", AutoMatchedCount, TotalCount,
        (AutoMatchRate * 100.0).ToString("0", CultureInfo.InvariantCulture));
    public string ApplyLabel => LocalizationText.Get("CadAlignApply", "Apply to Plant");
    public string TargetHint => LocalizationText.Get("CadAlignTargetHint", "Matched placeholders become stations in the imported CAD line. Unmatched rows are skipped.");
    public bool HasApplyResult => _applyResult != null;
    public CadAlignmentApplyResult? ApplyResult => _applyResult;
    public string StatusText { get => _statusText; private set { if (SetProperty(ref _statusText, value)) OnPropertyChanged(nameof(HasStatusText)); } }
    public bool HasStatusText => !string.IsNullOrEmpty(_statusText);

    /// <summary>Raised after <see cref="ApplyCommand"/> ran with the apply outcome.</summary>
    public event Action<CadAlignmentApplyResult>? Applied;

    /// <summary>Selections for every row (unmatched rows carry <c>ModelId == null</c>).</summary>
    public IReadOnlyList<CadAlignmentSelection> GetSelections()
        => Rows.Select(r => new CadAlignmentSelection(r.Candidate, r.SelectedModelOption?.ModelId)).ToList();

    /// <summary>Select the option for <paramref name="modelId"/> (null = Unmatched) on row <paramref name="rowIndex"/>.</summary>
    public bool SelectModel(int rowIndex, string? modelId)
    {
        if (rowIndex < 0 || rowIndex >= Rows.Count) return false;
        return Rows[rowIndex].SelectModel(modelId);
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Apply()
    {
        CadAlignmentApplyResult result = _apply != null
            ? _apply(this)
            : new CadAlignmentApplyResult
            {
                Applied = false,
                FailureMessage = LocalizationText.Get("CadAlignmentNoTargetLine", "No target line is available. Import the CAD file first or select a line.")
            };
        _applyResult = result;
        StatusText = result.Applied
            ? LocalizationText.Format("CadAlignmentStatusApplied", "Aligned CAD placeholders: {0} station(s) added, {1} skipped.", result.AddedCount, result.SkippedCount)
            : result.FailureMessage ?? LocalizationText.Get("CadAlignApplyFailed", "Could not apply the alignment.");
        OnPropertyChanged(nameof(ApplyResult));
        OnPropertyChanged(nameof(HasApplyResult));
        Applied?.Invoke(result);
    }

    private void NotifyRowChanged()
    {
        OnPropertyChanged(nameof(MatchedCount));
        OnPropertyChanged(nameof(UnmatchedCount));
        OnPropertyChanged(nameof(AutoMatchedCount));
        OnPropertyChanged(nameof(CountsText));
        OnPropertyChanged(nameof(AutoMatchText));
        OnPropertyChanged(nameof(AutoMatchRate));
        OnPropertyChanged(nameof(CanApply));
        ApplyCommand.NotifyCanExecuteChanged();
    }
}
