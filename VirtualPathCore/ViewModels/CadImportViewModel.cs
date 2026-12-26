using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Services.Cad;

namespace VirtualPathCore.ViewModels;

/// <summary>Wizard states of the CAD import dialog.</summary>
public enum CadImportState
{
    Idle,
    Converting,
    Success,
    Error,
    Cancelled
}

/// <summary>One entry of the requested format combo box (<c>auto</c>, <c>dxf</c>, <c>step</c>, <c>ifc</c>).</summary>
public sealed class CadImportFormatOption
{
    public string Value { get; init; } = "auto";
    public string Label { get; init; } = "";
    public override string ToString() => Label;
}

/// <summary>
/// UI-free state machine for the CAD import wizard: file / format / deflection / target selection,
/// conversion progress, cancellation, success summary, structured error card and the hand-off to the
/// placeholder-alignment step. The converter is injected so tests drive every state without Python.
/// </summary>
public partial class CadImportViewModel : ViewModelBase
{
    private readonly PlantEditorViewModel? _editor;
    private readonly Func<CadImportRequest, IProgress<CadConversionProgress>, CancellationToken, Task<CadImportResult>> _converter;
    private CadConversionService? _service;
    private CancellationTokenSource? _cts;
    private string? _lastAppliedLineId;
    private bool _autoName = true;
    private bool _settingName;

    public CadImportViewModel(
        PlantEditorViewModel? editor = null,
        Func<CadImportRequest, IProgress<CadConversionProgress>, CancellationToken, Task<CadImportResult>>? converter = null,
        CadConversionService? service = null,
        string? initialInputPath = null)
    {
        _editor = editor;
        _service = service;
        _converter = converter ?? ((request, progress, ct) =>
        {
            _service ??= new CadConversionService();
            return _service.ConvertAsync(request.InputPath, request.Format, request.Deflection, progress, ct);
        });

        FormatOptions.Add(new CadImportFormatOption { Value = "auto", Label = LocalizationText.Get("CadFormatAuto", "Auto detect") });
        FormatOptions.Add(new CadImportFormatOption { Value = "dxf", Label = "DXF" });
        FormatOptions.Add(new CadImportFormatOption { Value = "step", Label = "STEP" });
        FormatOptions.Add(new CadImportFormatOption { Value = "ifc", Label = "IFC" });
        SelectedFormatOption = FormatOptions[0];

        RefreshTargets();

        if (!string.IsNullOrWhiteSpace(initialInputPath))
            InputPath = initialInputPath;
    }

    // ---------- form properties ----------

    public ObservableCollection<CadImportFormatOption> FormatOptions { get; } = new();

    [ObservableProperty]
    private CadImportFormatOption? _selectedFormatOption;

    [ObservableProperty]
    private string _inputPath = "";

    [ObservableProperty]
    private string _detectedFormat = "";

    [ObservableProperty]
    private string _deflectionText = "1.0";

    [ObservableProperty]
    private string _name = "";

    public ObservableCollection<CadImportTargetOption> TargetOptions { get; } = new();

    [ObservableProperty]
    private CadImportTargetOption? _selectedTargetOption;

    public string SelectedFormat => SelectedFormatOption?.Value ?? "auto";
    public string DetectedFormatLabel => CadImportPlanner.DescribeDetectedFormat(DetectedFormat);
    public bool HasDetectedFormat => !string.IsNullOrEmpty(DetectedFormat);
    public bool DetectedFormatIsUnsupported => DetectedFormat is "dwg" or "";

    public string AllFormatsLabel => LocalizationText.Get("CadFieldFormat", "Format");
    public string TargetLabel => LocalizationText.Get("CadFieldTarget", "Target");
    public string NameLabel => LocalizationText.Get("CadFieldName", "Name");
    public string DeflectionLabel => LocalizationText.Get("CadFieldDeflection", "Deflection");
    public string DeflectionUnitLabel => "mm";

    // ---------- state / progress ----------

    [ObservableProperty]
    private CadImportState _state = CadImportState.Idle;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private string _progressStage = "";

    [ObservableProperty]
    private string _stageText = "";

    private string _validationError = "";
    public string ValidationError
    {
        get => _validationError;
        private set
        {
            if (SetProperty(ref _validationError, value))
                OnPropertyChanged(nameof(HasValidationError));
        }
    }

    public bool HasValidationError => !string.IsNullOrEmpty(ValidationError);

    public double ProgressPercent => ProgressValue * 100.0;
    public bool IsIdle => State == CadImportState.Idle;
    public bool IsConverting => State == CadImportState.Converting;
    public bool IsSuccess => State == CadImportState.Success;
    public bool IsError => State == CadImportState.Error;
    public bool IsCancelled => State == CadImportState.Cancelled;
    public bool IsFormEnabled => State != CadImportState.Converting && State != CadImportState.Success;
    public bool CanStart => State != CadImportState.Converting && !string.IsNullOrWhiteSpace(InputPath);
    public bool CanCancel => State == CadImportState.Converting;
    public bool CanOpenAlignment => State == CadImportState.Success && Result != null;
    public bool CanFinish => State == CadImportState.Success;
    public bool CanReset => State is CadImportState.Success or CadImportState.Error or CadImportState.Cancelled;

    // ---------- outcome ----------

    private CadImportResult? _result;
    public CadImportResult? Result
    {
        get => _result;
        private set
        {
            if (!SetProperty(ref _result, value)) return;
            OnPropertyChanged(nameof(HasResult));
            OnPropertyChanged(nameof(CanOpenAlignment));
            OpenAlignmentCommand.NotifyCanExecuteChanged();
        }
    }

    public bool HasResult => Result != null;

    private CadImportSummary? _summary;
    public CadImportSummary? Summary
    {
        get => _summary;
        private set
        {
            if (!SetProperty(ref _summary, value)) return;
            OnPropertyChanged(nameof(HasSummary));
            OnPropertyChanged(nameof(HasSummaryBbox));
            OnPropertyChanged(nameof(SummaryFormatLine));
            OnPropertyChanged(nameof(SummaryGeometryLine));
            OnPropertyChanged(nameof(SummaryPlaceholderLine));
            OnPropertyChanged(nameof(SummaryBboxLine));
            OnPropertyChanged(nameof(SummaryBboxRangeLine));
            OnPropertyChanged(nameof(SummarySourceLine));
            OnPropertyChanged(nameof(SummaryWarningsLine));
            OnPropertyChanged(nameof(Warnings));
            OnPropertyChanged(nameof(HasWarnings));
            OnPropertyChanged(nameof(PlaceholderCount));
            OnPropertyChanged(nameof(HasPlaceholders));
        }
    }

    private CadImportError? _error;
    public CadImportError? Error
    {
        get => _error;
        private set
        {
            if (!SetProperty(ref _error, value)) return;
            OnPropertyChanged(nameof(HasError));
            OnPropertyChanged(nameof(ErrorTitle));
            OnPropertyChanged(nameof(ErrorMessage));
            OnPropertyChanged(nameof(ErrorHint));
            OnPropertyChanged(nameof(HasErrorHint));
            OnPropertyChanged(nameof(HasErrorCode));
            OnPropertyChanged(nameof(ErrorCode));
        }
    }

    public bool HasSummary => Summary != null;
    public bool HasSummaryBbox => Summary != null && !string.IsNullOrEmpty(Summary.BboxSizeText);

    public string SummaryFormatLine => Summary == null
        ? ""
        : LocalizationText.Format("CadSummaryFormatLine", "Format: {0} · deflection {1:0.###} mm", Summary.Format.ToUpperInvariant(), Summary.Deflection);

    public string SummaryGeometryLine => Summary == null
        ? ""
        : LocalizationText.Format("CadSummaryGeometryLine", "Nodes: {0} · Layers: {1} · Triangles: {2} · Vertices: {3}",
            Summary.NodeCount, Summary.LayerCount, Summary.TriangleCount, Summary.VertexCount);

    public string SummaryPlaceholderLine => Summary == null
        ? ""
        : LocalizationText.Format("CadSummaryPlaceholderLine", "Placeholders: {0} — available for equipment alignment", Summary.PlaceholderCount);

    public string SummaryBboxLine => Summary == null || string.IsNullOrEmpty(Summary.BboxSizeText)
        ? ""
        : LocalizationText.Format("CadSummaryBboxLine", "Bounding box: {0}", Summary.BboxSizeText);

    public string SummaryBboxRangeLine => Summary == null || string.IsNullOrEmpty(Summary.BboxText) ? "" : Summary.BboxText;

    public string SummarySourceLine => Summary == null
        ? ""
        : LocalizationText.Format("CadSummarySourceLine", "Output: {0}{1}", Path.GetFileName(Summary.GlbPath),
            Summary.FromCache ? LocalizationText.Get("CadSummaryFromCache", " (from cache)") : "");

    public string SummaryWarningsLine => Summary == null
        ? ""
        : LocalizationText.Format("CadSummaryWarningsLine", "Warnings: {0}", Summary.WarningCount);

    public IReadOnlyList<string> Warnings => Summary?.Warnings ?? Array.Empty<string>();
    public bool HasWarnings => Warnings.Count > 0;
    public int PlaceholderCount => Summary?.PlaceholderCount ?? 0;
    public bool HasPlaceholders => PlaceholderCount > 0;

    public bool HasError => Error != null;
    public bool HasErrorHint => Error != null && !string.IsNullOrEmpty(Error.Hint);
    public bool HasErrorCode => Error != null && !string.IsNullOrEmpty(Error.Code);
    public string ErrorTitle => Error?.Title ?? "";
    public string ErrorMessage => Error?.Message ?? "";
    public string ErrorHint => Error?.Hint ?? "";
    public string ErrorCode => Error?.Code ?? "";

    // ---------- events ----------

    /// <summary>Raised when the user chooses "Open placeholder alignment" after a successful conversion.</summary>
    public event Action<CadImportResult, string>? OpenAlignmentRequested;

    /// <summary>Raised when the user finishes the wizard after a successful conversion.</summary>
    public event Action? FinishedRequested;

    // ---------- notifications ----------

    partial void OnSelectedFormatOptionChanged(CadImportFormatOption? value)
    {
        OnPropertyChanged(nameof(SelectedFormat));
        ClearValidation();
    }

    partial void OnSelectedTargetOptionChanged(CadImportTargetOption? value) => ClearValidation();

    partial void OnDeflectionTextChanged(string value) => ClearValidation();

    partial void OnDetectedFormatChanged(string value)
    {
        OnPropertyChanged(nameof(DetectedFormatLabel));
        OnPropertyChanged(nameof(HasDetectedFormat));
        OnPropertyChanged(nameof(DetectedFormatIsUnsupported));
    }

    partial void OnProgressValueChanged(double value) => OnPropertyChanged(nameof(ProgressPercent));

    partial void OnInputPathChanged(string value)
    {
        DetectedFormat = CadImportPlanner.DetectFormat(value);
        if (_autoName)
        {
            string stem = "";
            try
            {
                stem = Path.GetFileNameWithoutExtension((value ?? "").Trim());
            }
            catch (ArgumentException)
            {
                stem = "";
            }
            _settingName = true;
            try
            {
                Name = stem;
            }
            finally
            {
                _settingName = false;
            }
        }
        ClearOutcome();
        StartCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanStart));
    }

    partial void OnNameChanged(string value)
    {
        if (!_settingName)
            _autoName = string.IsNullOrWhiteSpace(value);
        ClearValidation();
    }

    partial void OnStateChanged(CadImportState value)
    {
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(IsConverting));
        OnPropertyChanged(nameof(IsSuccess));
        OnPropertyChanged(nameof(IsError));
        OnPropertyChanged(nameof(IsCancelled));
        OnPropertyChanged(nameof(IsFormEnabled));
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CanOpenAlignment));
        OnPropertyChanged(nameof(CanFinish));
        OnPropertyChanged(nameof(CanReset));
        StartCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        OpenAlignmentCommand.NotifyCanExecuteChanged();
        FinishCommand.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();
    }

    // ---------- public helpers for the host dialog ----------

    /// <summary>Rebuild target options from the editor's plant; <paramref name="preferredZoneId"/> defaults to the selection's zone.</summary>
    public void RefreshTargets(string? preferredZoneId = null)
    {
        if (State == CadImportState.Converting) return;
        string? preferred = preferredZoneId ?? _editor?.TargetZone?.Id;
        IReadOnlyList<CadImportTargetOption> options = CadImportPlanner.BuildTargetOptions(_editor?.Plant, preferred);
        TargetOptions.Clear();
        foreach (CadImportTargetOption option in options)
            TargetOptions.Add(option);
        SelectedTargetOption = CadImportPlanner.SelectDefaultTarget(options, preferred);
    }

    /// <summary>Populate the wizard with a file chosen in the picker (keeps the target selection in sync).</summary>
    public void SetInputFile(string? path)
    {
        if (State == CadImportState.Converting) return;
        RefreshTargets();
        InputPath = path ?? "";
    }

    /// <summary>Create the alignment view model for the successful result when an editor is attached (else null).</summary>
    public CadAlignmentViewModel? CreateAlignmentViewModel()
        => _editor != null && Result != null ? _editor.CreateCadAlignmentViewModel(Result, _lastAppliedLineId) : null;

    // ---------- commands ----------

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (State == CadImportState.Converting) return;

        ValidationError = "";
        Error = null;
        Result = null;
        Summary = null;

        string deflectionText = DeflectionText;
        if (!TryParseDeflection(deflectionText, out double deflection))
        {
            ValidationError = LocalizationText.Get("CadErrDeflectionInvalid",
                "Deflection must be a finite number greater than 0 and at most 1000 mm (default 1.0).");
            OnPropertyChanged(nameof(HasValidationError));
            State = CadImportState.Idle;
            return;
        }

        CadImportTarget target = SelectedTargetOption?.Target ?? CadImportTarget.NewZone();
        string? explicitName = string.IsNullOrWhiteSpace(Name) ? null : Name.Trim();
        var request = new CadImportRequest
        {
            InputPath = (InputPath ?? "").Trim(),
            Format = SelectedFormat,
            Deflection = deflection,
            Target = target,
            Name = explicitName
        };

        if (!CadImportPlanner.TryBuildPlan(request, _editor?.Plant, out CadImportPlan plan, out IReadOnlyList<VirtualPathCore.Models.ValidationIssue> issues))
        {
            ValidationError = string.Join("\n", issues.Select(i => i.Message));
            OnPropertyChanged(nameof(HasValidationError));
            State = CadImportState.Idle;
            return;
        }

        // Send the resolved values (normalized path / explicit name) to the converter.
        var effectiveRequest = new CadImportRequest
        {
            InputPath = plan.InputPath,
            Format = plan.Format,
            Deflection = plan.Deflection,
            Target = target,
            Name = plan.ImportName
        };

        // Each run owns its token source. Cancel() can race with the finally that releases the source (a
        // concurrent caller in tests or a queued click right after the conversion completed), so Cancel never
        // touches a disposed source and the run identity is forwarded to the progress relay so queued progress
        // posts from a previous run cannot overwrite this run's state.
        var cts = new CancellationTokenSource();
        _cts = cts;
        CancellationToken token = cts.Token;
        ProgressValue = 0.0;
        ProgressStage = CadProgressStages.Start;
        StageText = LocalizationText.Get("CadStageStarting", "Starting conversion...");
        State = CadImportState.Converting;

        var relay = new CadProgressRelay(progress => OnProgress(progress, cts));
        try
        {
            CadImportResult result = await _converter(effectiveRequest, relay, token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();

            string? lineId = null;
            if (_editor != null)
            {
                CadImportApplyResult applied = _editor.ApplyCadImport(result, effectiveRequest.Target, effectiveRequest.Name);
                lineId = applied.LineId;
            }
            _lastAppliedLineId = lineId;

            Result = result;
            Summary = CadImportPlanner.Summarize(result);
            ProgressValue = 1.0;
            ProgressStage = CadProgressStages.Done;
            StageText = LocalizationText.Get("CadStageDone", "Conversion complete");
            State = CadImportState.Success;
        }
        catch (OperationCanceledException)
        {
            ProgressValue = 0.0;
            StageText = LocalizationText.Get("CadStageCancelled", "Conversion cancelled.");
            State = CadImportState.Cancelled;
        }
        catch (Exception ex)
        {
            Error = CadImportPlanner.DescribeError(ex, InputPath);
            StageText = "";
            State = CadImportState.Error;
        }
        finally
        {
            if (ReferenceEquals(_cts, cts))
                _cts = null;
            cts.Dispose();
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        try
        {
            _cts?.Cancel();
        }
        catch (Exception ex) when (ex is ObjectDisposedException or AggregateException)
        {
            // The conversion finished concurrently and already released its token source, or a cancellation
            // callback failed; cancelling is best-effort user input.
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenAlignment))]
    private void OpenAlignment()
    {
        if (Result != null)
            OpenAlignmentRequested?.Invoke(Result, _lastAppliedLineId ?? "");
    }

    [RelayCommand(CanExecute = nameof(CanFinish))]
    private void Finish() => FinishedRequested?.Invoke();

    [RelayCommand(CanExecute = nameof(CanReset))]
    private void Reset()
    {
        ClearOutcome();
        ValidationError = "";
    }

    // ---------- progress + helpers ----------

    private void OnProgress(CadConversionProgress progress, CancellationTokenSource run)
    {
        // Progress posts are queued on the UI SynchronizationContext: drop any that arrive after this run was
        // cancelled/cancelled-by-reset, superseded, or already completed (so "Conversion complete" stays final).
        if (progress == null || State != CadImportState.Converting || !ReferenceEquals(_cts, run))
            return;
        ProgressValue = Math.Clamp(progress.Progress, 0.0, 1.0);
        ProgressStage = progress.Stage ?? "";
        string stage = StageLabel(progress.Stage);
        string? message = progress.Message;
        StageText = string.IsNullOrWhiteSpace(message)
            ? stage
            : string.IsNullOrWhiteSpace(stage) ? message! : stage + " — " + message;
    }

    private static string StageLabel(string? stage) => (stage ?? "").ToLowerInvariant() switch
    {
        CadProgressStages.Start => LocalizationText.Get("CadStageStarting", "Starting conversion..."),
        CadProgressStages.Detect => LocalizationText.Get("CadStageDetect", "Detecting format..."),
        CadProgressStages.Parse => LocalizationText.Get("CadStageParse", "Parsing drawing..."),
        CadProgressStages.Convert or "tessellate" => LocalizationText.Get("CadStageConvert", "Building geometry..."),
        CadProgressStages.Export => LocalizationText.Get("CadStageExport", "Writing model.glb..."),
        CadProgressStages.Done => LocalizationText.Get("CadStageDone", "Conversion complete"),
        CadProgressStages.Cache => LocalizationText.Get("CadStageCache", "Using cached conversion..."),
        CadProgressStages.Error => LocalizationText.Get("CadStageError", "Conversion failed"),
        _ => ""
    };

    private static bool TryParseDeflection(string? text, out double deflection)
        => CadImportPlanner.TryParseDeflection(text, out deflection);

    private void ClearValidation()
    {
        if (!string.IsNullOrEmpty(_validationError))
            ValidationError = "";
    }

    private void ClearOutcome()
    {
        _lastAppliedLineId = null;
        if (State != CadImportState.Idle)
        {
            Result = null;
            Summary = null;
            Error = null;
            ProgressValue = 0.0;
            ProgressStage = "";
            StageText = "";
            State = CadImportState.Idle;
        }
        ClearValidation();
    }

    /// <summary>Progress sink that stays on the calling (UI) thread when a SynchronizationContext exists, else runs inline.</summary>
    private sealed class CadProgressRelay : IProgress<CadConversionProgress>
    {
        private readonly Action<CadConversionProgress> _handler;
        private readonly SynchronizationContext? _context;

        public CadProgressRelay(Action<CadConversionProgress> handler)
        {
            _handler = handler;
            _context = SynchronizationContext.Current;
        }

        public void Report(CadConversionProgress value)
        {
            if (_context != null && !ReferenceEquals(SynchronizationContext.Current, _context))
                _context.Post(_ => _handler(value), null);
            else
                _handler(value);
        }
    }
}
