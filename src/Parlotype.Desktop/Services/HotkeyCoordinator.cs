using System.ComponentModel;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using Parlotype.Core.Audio;
using Parlotype.Core.Hotkeys;
using Parlotype.Desktop.Resources;
using Parlotype.Desktop.ViewModels;
using Parlotype.Desktop.ViewModels.Settings;

namespace Parlotype.Desktop.Services;

/// <summary>
/// Bridges <see cref="IGlobalHotkeyService"/> to the window manager and the
/// transcribe view model: gestures come in as intent, and go out as window and
/// recording operations. Also reports recording state back to the hotkey
/// service, which needs it for toggle gestures and for Escape.
/// </summary>
public sealed class HotkeyCoordinator : IDisposable
{
    private readonly IGlobalHotkeyService? _hotkeyService;
    private readonly IWindowManager _windowManager;
    private readonly TranscribeViewModel _transcribeViewModel;
    private readonly ILogger<HotkeyCoordinator> _logger;
    private bool _started;

    public HotkeyCoordinator(
        IWindowManager windowManager,
        TranscribeViewModel transcribeViewModel,
        ILogger<HotkeyCoordinator> logger,
        IGlobalHotkeyService? hotkeyService = null)
    {
        _windowManager = windowManager;
        _transcribeViewModel = transcribeViewModel;
        _logger = logger;
        _hotkeyService = hotkeyService;

        if (_hotkeyService is not null)
        {
            _hotkeyService.DictationStartRequested += OnStartRequested;
            _hotkeyService.DictationStopRequested += OnStopRequested;
            _hotkeyService.DictationCancelRequested += OnCancelRequested;
            _hotkeyService.BindingsChanged += OnBindingsChanged;
            _transcribeViewModel.PropertyChanged += OnTranscribePropertyChanged;

            // The hint is composed here (Desktop), not read from a binding, so a
            // live interface-language switch needs its own trigger to refresh it
            // (ADR-064 amendment).
            Localizer.Instance.CultureChanged += OnCultureChanged;
        }
    }

    private void OnCultureChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(RefreshHotkeyHint);

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_hotkeyService is null || _started)
            return;

        try
        {
            await _hotkeyService.StartAsync(cancellationToken);
            _started = true;
            RefreshHotkeyHint();

            _logger.LogInformation("Global hotkey service started ({Bindings})",
                string.Join(", ", _hotkeyService.Bindings.Select(b => b.DisplayString)));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start global hotkey service");
        }
    }

    private void OnStartRequested(object? sender, DictationStartEventArgs e) =>
        PostGuarded("start", () =>
        {
            // Transient HUD, not a plain unfocused show: the widget hides
            // itself once this session settles (ADR-068).
            _windowManager.ShowTranscribeForDictation();
            return _transcribeViewModel.StartRecordingAsync(e.HoldScoped);
        });

    private void OnStopRequested(object? sender, EventArgs e) =>
        PostGuarded("stop", () => _transcribeViewModel.StopRecordingAsync());

    private void OnCancelRequested(object? sender, EventArgs e) =>
        PostGuarded("cancel", () => _transcribeViewModel.CancelRecordingAsync());

    /// <summary>
    /// Runs a gesture's reaction on the UI thread. Nothing awaits it, so an
    /// exception escaping would reach the dispatcher unhandled and take the
    /// process down; it is logged here instead and the next gesture still works.
    /// </summary>
    private void PostGuarded(string gesture, Func<Task> action) =>
        Dispatcher.UIThread.Post(() => _ = RunGuardedAsync(gesture, action));

    private async Task RunGuardedAsync(string gesture, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Dictation {Gesture} gesture failed", gesture);
        }
    }

    private void OnBindingsChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(RefreshHotkeyHint);

    /// <summary>
    /// Keeps the hotkey service's view of "are we dictating" honest. Recording
    /// also starts and stops from the widget's button and can fail outright
    /// during a model load, none of which the keyboard hook can see.
    /// </summary>
    private void OnTranscribePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(TranscribeViewModel.IsRecording)
            or nameof(TranscribeViewModel.RecordingState)))
            return;

        // Loading counts as active so Escape can abandon a start that is still
        // waiting on the model.
        var active = _transcribeViewModel.IsRecording
                     || _transcribeViewModel.RecordingState == RecordingState.Loading;

        _hotkeyService?.SetDictationActive(active);
    }

    private void RefreshHotkeyHint()
    {
        if (_hotkeyService is null)
            return;

        _transcribeViewModel.SetHotkeyHint(HotkeyText.Hint(_hotkeyService.Bindings));
    }

    public void Dispose()
    {
        if (_hotkeyService is not null)
        {
            _hotkeyService.DictationStartRequested -= OnStartRequested;
            _hotkeyService.DictationStopRequested -= OnStopRequested;
            _hotkeyService.DictationCancelRequested -= OnCancelRequested;
            _hotkeyService.BindingsChanged -= OnBindingsChanged;
            _transcribeViewModel.PropertyChanged -= OnTranscribePropertyChanged;
            Localizer.Instance.CultureChanged -= OnCultureChanged;

            try { _hotkeyService.StopAsync().GetAwaiter().GetResult(); }
            catch (Exception ex) { _logger.LogError(ex, "Failed to stop hotkey service"); }
        }
    }
}
