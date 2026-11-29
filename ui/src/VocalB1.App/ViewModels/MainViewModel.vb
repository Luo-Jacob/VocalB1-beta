Imports System.Collections.ObjectModel
Imports System.Diagnostics
Imports System.IO
Imports System.Text.Json
Imports System.Threading
Imports System.Windows
Imports System.Windows.Input
Imports System.Windows.Media
Imports System.Windows.Media.Imaging
Imports System.Windows.Threading
Imports Microsoft.Win32
Imports VocalB1.App.Controls
Imports VocalB1.App.Infrastructure
Imports VocalB1.App.Services
Imports VocalB1.Core.Abstractions
Imports VocalB1.Core.Audio
Imports VocalB1.Core.Configuration
Imports VocalB1.Core.Dictionaries
Imports VocalB1.Core.Diagnostics
Imports VocalB1.Core.Library
Imports VocalB1.Core.Models
Imports VocalB1.Core.Pitch
Imports VocalB1.Core.Serialization
Imports VocalB1.Engine.Audio
Imports VocalB1.PluginHost
Imports VocalB1.PluginSdk

Namespace ViewModels

    ''' <summary>
    ''' Main window ViewModel for the v3/v4 object-library model plus plugin host integration.
    ''' </summary>
    Public NotInheritable Class MainViewModel
        Inherits ObservableObject
        Implements INodeGraphHost

        Private Const MaxLogEntries As Integer = 500
        Private Const MaxUndoSteps As Integer = 100
        Private Const FramesPerBeatConstant As Double = 12000.0
        Private Const DefaultLyricUnitBeats As Double = 1.0
        Private Const LyricBlockPitch As String = "D4"

        Private ReadOnly _services As AppServices
        Private ReadOnly _appVersion As String
        Private ReadOnly _undoStack As New List(Of ProjectDocument)()
        Private ReadOnly _redoStack As New List(Of ProjectDocument)()
        Private ReadOnly _playheadTimer As DispatcherTimer
        Private ReadOnly _pluginHostContext As PluginHostContextAdapter

        Private _project As ProjectDocument
        Private _projectPath As String
        Private _savedSnapshot As String = String.Empty
        Private _libraryIcon As ImageSource
        Private _renderCts As CancellationTokenSource
        Private _lastMixPath As String
        Private _bgmMixPath As String
        Private _bgmMixKey As String

        Private _selectedLyric As LyricRow
        Private _selectedParameterSet As ParameterSetRow
        Private _selectedSinger As SingerRow
        Private _selectedSegment As SegmentRow
        Private _selectedUnit As LyricUnitRow
        Private _selectedParameterKey As ParameterKeyRow
        Private _selectedNode As ParameterNode
        Private _selectedNodeRow As NodeRow
        Private _selectedLibraryItem As LibraryEntry
        Private _selectedDictionaryEntry As DictionaryEntryRow
        Private _selectedLanguage As LanguageRow

        Private _selectedInstrumentTrack As InstrumentTrackRow
        Private _selectedMasterEffect As EffectSlotRow
        Private _selectedPluginWorkspaceView As WorkspaceViewTabRow
        Private _selectedInstrumentDescriptor As InstrumentDescriptorRow
        Private _selectedEffectDescriptor As EffectDescriptorRow
        Private _selectedPluginNodeChoice As PluginNodeChoiceRow
        Private _activeInstrumentEditor As FrameworkElement
        Private _activeEffectEditor As FrameworkElement

        Private _editSingerGraph As Boolean
        Private _graphRevision As Integer
        Private _frameRevision As Integer
        Private _isBusy As Boolean
        Private _isPlaying As Boolean
        Private _isAnalyzingVoicebank As Boolean
        Private _analysisProgress As Double
        Private _analysisBankName As String = String.Empty
        Private _analysisCurrentSample As String = String.Empty
        Private _analysisRunning As Integer
        Private _isPencil As Boolean
        Private _isLightTheme As Boolean
        Private _languageReady As Boolean
        Private _syncingRows As Boolean
        Private _rollMode As PianoRollMode = PianoRollMode.Notes
        Private _gridDivisionIndex As Integer
        Private _selectedNoteIndex As Integer?
        Private _selectedPitchIndex As Integer?
        Private _rollRevision As Integer = 1
        Private _playheadBeat As Double?
        Private _statusText As String = "就绪"
        Private _statusFormat As String
        Private _statusArgs As Object()
        Private _previewInfo As String = "尚未渲染"
        Private _previewFormat As String
        Private _previewArgs As Object()
        Private _playbackSeconds As Double
        Private _livePlaybackSeconds As Double
        Private _selectedEngineBackend As EngineBackendItem
        Private ReadOnly _engineBackends As New ObservableCollection(Of EngineBackendItem)()
        Private ReadOnly _preferences As UiPreferences
        Private _lyricInput As String = String.Empty
        Private _lyricStatus As String = "输入歌词后按回车，按字典分解为最小声库单位"
        Private _lyricStatusFormat As String
        Private _lyricStatusArgs As Object()
        Private _unitFormantText As String = String.Empty
        Private _newNodeKind As NodeKind = NodeKind.TimeInput

        Private ReadOnly _analysisSync As New Object()
        Private ReadOnly _analysisTasks As New Dictionary(Of String, Task(Of Boolean))(StringComparer.OrdinalIgnoreCase)

        Private _dictionary As UserDictionary
        Private _dictionaryPath As String
        Private _dictionaryStartBeat As Double = 1.0
        Private _dictionaryBeats As Double = 1.0
        Private _dictionaryDstPitch As String = "G4"

        Private _loopEnabled As Boolean
        Private _loopStartBeat As Double = 1.0
        Private _loopEndBeat As Double = 5.0
        Private _metronomeEnabled As Boolean
        Private _lastMetronomeBeat As Integer = -1
        Private _renderPerfText As String = "C11 就绪"
        Private ReadOnly _lastStemPaths As New List(Of String)()
        Private ReadOnly _undoDescriptions As New List(Of String)()
        Private ReadOnly _autoSaveTimer As DispatcherTimer
        Private ReadOnly _waveformProvider As New WaveformProvider()
        Private _backgroundWaveform As WaveformData
        Private _waveformStartBeat As Double = 1.0
        Private _waveformDurationBeats As Double = 0.0

        Public Event LayoutChanged As EventHandler

        Public Sub New(services As AppServices)
            _services = services
            _appVersion = ReadAppVersion(services.Options.RepositoryRoot)
            _project = ProjectFactory.CreateEmpty(services.Options.LibraryRoot)
            _pluginHostContext = New PluginHostContextAdapter(Me)

            _preferences = UiPreferences.Load()
            MotionHelper.Enabled = _preferences.MotionEnabled
            ThemeManager.ApplyMode(_preferences.ThemeMode, _preferences.AccentPreset, _preferences.BackdropMode, _preferences.CustomAccentHex, _preferences.CardCornerRadius)
            _isLightTheme = ThemeManager.IsLight

            _engineBackends.Add(New EngineBackendItem(EngineBackend.NativeC, "原生 C 引擎"))
            _engineBackends.Add(New EngineBackendItem(EngineBackend.Python, "Python 引擎"))
            _selectedEngineBackend = If(_engineBackends.FirstOrDefault(Function(x) x.Backend = services.SwitchableEngine.ActiveBackend), _engineBackends(0))
            AddHandler services.SwitchableEngine.BackendChanged, Sub() OnPropertyChanged(NameOf(EngineInfo))

            LanguageService.Initialize(services.Options.RepositoryRoot)
            RebuildLanguages()

            NewProjectCommand = New RelayCommand(Sub() NewProject())
            OpenProjectCommand = New RelayCommand(Sub() OpenProject())
            SaveProjectCommand = New RelayCommand(Sub() SaveProject())
            LoadDemoCommand = New RelayCommand(Sub() LoadDemo())
            UndoCommand = New RelayCommand(Sub() Undo(), Function() _undoStack.Count > 0 AndAlso CanEdit)
            RedoCommand = New RelayCommand(Sub() Redo(), Function() _redoStack.Count > 0 AndAlso CanEdit)
            DeleteSelectionCommand = New RelayCommand(Sub() DeleteSelection(), Function() CanEdit)
            ToggleRollModeCommand = New RelayCommand(Sub() ToggleRollMode())
            CommitLyricCommand = New RelayCommand(Sub() CommitLyric(), Function() CanEdit AndAlso ActiveLyric IsNot Nothing)
            ApplyUnitFormantsCommand = New RelayCommand(Sub() ApplyUnitFormants(), Function() CanEdit AndAlso SelectedUnit IsNot Nothing)
            ClearUnitFormantsCommand = New RelayCommand(Sub() ClearUnitFormants(), Function() CanEdit AndAlso SelectedUnit IsNot Nothing)

            AddLyricCommand = New RelayCommand(Sub() AddLyric(), Function() CanEdit)
            RemoveLyricCommand = New RelayCommand(Sub() RemoveLyric(), Function() CanEdit AndAlso SelectedLyric IsNot Nothing)
            DuplicateLyricCommand = New RelayCommand(Sub() DuplicateLyric(), Function() CanEdit AndAlso SelectedLyric IsNot Nothing)
            ToggleLyricFakeCommand = New RelayCommand(Sub() ToggleLyricFake(), Function() CanEdit AndAlso SelectedLyric IsNot Nothing)

            AddParameterSetCommand = New RelayCommand(Sub() AddParameterSet(), Function() CanEdit)
            RemoveParameterSetCommand = New RelayCommand(Sub() RemoveParameterSet(), Function() CanEdit AndAlso SelectedParameterSet IsNot Nothing)
            DuplicateParameterSetCommand = New RelayCommand(Sub() DuplicateParameterSet(), Function() CanEdit AndAlso SelectedParameterSet IsNot Nothing)
            ToggleParameterFakeCommand = New RelayCommand(Sub() ToggleParameterFake(), Function() CanEdit AndAlso SelectedParameterSet IsNot Nothing)

            AddSingerCommand = New RelayCommand(Sub() AddSinger(), Function() CanEdit)
            RemoveSingerCommand = New RelayCommand(Sub() RemoveSinger(), Function() CanEdit AndAlso SelectedSinger IsNot Nothing)
            DuplicateSingerCommand = New RelayCommand(Sub() DuplicateSinger(), Function() CanEdit AndAlso SelectedSinger IsNot Nothing)
            ToggleSingerFakeCommand = New RelayCommand(Sub() ToggleSingerFake(), Function() CanEdit AndAlso SelectedSinger IsNot Nothing)
            PurgeOrphansCommand = New RelayCommand(Sub() PurgeOrphans(), Function() CanEdit)

            AddOutputNodeCommand = New RelayCommand(Sub() AddOutputNode(), Function() CanEdit AndAlso ActiveGraph IsNot Nothing)
            AddNodeCommand = New RelayCommand(Sub() AddNode(NewNodeKind), Function() CanEdit AndAlso ActiveGraph IsNot Nothing)
            RemoveNodeCommand = New RelayCommand(Sub() RemoveSelectedNode(), Function() CanEdit AndAlso SelectedNode IsNot Nothing)
            FrameGraphCommand = New RelayCommand(Sub() FrameGraph(), Function() ActiveGraph IsNot Nothing)

            RenderCommand = New AsyncRelayCommand(Function() RenderAsync(), Function() Not IsBusy, AddressOf ReportError)
            CancelRenderCommand = New RelayCommand(Sub() _renderCts?.Cancel(), Function() IsBusy)
            PlayCommand = New RelayCommand(Sub() TogglePlay())
            StopCommand = New RelayCommand(Sub() StopPlayback())

            ToggleThemeCommand = New RelayCommand(Sub() ToggleTheme())
            ImportLanguageCommand = New RelayCommand(Sub() ImportLanguagePack())
            OpenHelpCommand = New RelayCommand(Sub() OpenHelp())
            ImportBgmCommand = New RelayCommand(Sub() ImportBgm(), Function() CanEdit)
            ClearBgmCommand = New RelayCommand(Sub() ClearBgm(), Function() CanEdit AndAlso HasBgm)
            RefreshLibraryCommand = New RelayCommand(Sub() RefreshLibrary())
            AddLibraryItemCommand = New RelayCommand(Sub(p) AddLibraryItem(TryCast(p, LibraryEntry)), Function() CanEdit)
            ImportDictionaryCommand = New RelayCommand(Sub() ImportDictionary())
            InsertDictionaryEntryCommand = New RelayCommand(Sub() InsertDictionaryEntry(), Function() CanEdit AndAlso _dictionary IsNot Nothing AndAlso SelectedDictionaryEntry IsNot Nothing)
            ExportLyricAssetCommand = New RelayCommand(Sub() ExportLyricAsset(), Function() SelectedLyric IsNot Nothing)
            ImportLyricAssetCommand = New RelayCommand(Sub() ImportLyricAsset(), Function() CanEdit)
            ExportParameterAssetCommand = New RelayCommand(Sub() ExportParameterAsset(), Function() SelectedParameterSet IsNot Nothing)
            ImportParameterAssetCommand = New RelayCommand(Sub() ImportParameterAsset(), Function() CanEdit)
            ExportTimbreCommand = New RelayCommand(Sub() ExportTimbre(), Function() SelectedParameterSet IsNot Nothing)
            ImportTimbreCommand = New RelayCommand(Sub() ImportTimbre(), Function() CanEdit AndAlso SelectedParameterSet IsNot Nothing)
            AnalyzeVoicebankCommand = New AsyncRelayCommand(Function() AnalyzeVoicebankAsync(), Function() SelectedSinger IsNot Nothing AndAlso Not IsBusy, AddressOf ReportError)

            ' Plugin commands
            OpenPluginManagerCommand = New RelayCommand(Sub() OpenPluginManager())
            ReloadPluginsCommand = New RelayCommand(Sub() ReloadPlugins())
            ImportCommunityPluginCommand = New RelayCommand(Sub() ImportCommunityPlugin())
            AddPluginNodeCommand = New RelayCommand(Sub() AddSelectedPluginNode(), Function() CanEdit AndAlso ActiveGraph IsNot Nothing AndAlso SelectedPluginNodeChoice IsNot Nothing)
            RunScoreActionCommand = New RelayCommand(Sub(p) RunScoreAction(TryCast(p, LoadedScoreActionItem)), Function(p) CanEdit AndAlso TypeOf p Is LoadedScoreActionItem)
            OpenPluginToolWindowCommand = New RelayCommand(Sub(p) OpenPluginToolWindow(TryCast(p, LoadedMenuItem)), Function(p) TypeOf p Is LoadedMenuItem)
            ImportWithPluginCommand = New RelayCommand(Sub() ImportWithPlugin(), Function() CanEdit AndAlso _services.Plugins.GetImportFormats().Count > 0)
            ExportWithPluginCommand = New RelayCommand(Sub() ExportWithPlugin(), Function() _services.Plugins.GetExportFormats().Count > 0)
            AddInstrumentTrackCommand = New RelayCommand(Sub() AddInstrumentTrack(), Function() CanEdit AndAlso SelectedInstrumentDescriptor IsNot Nothing)
            RemoveInstrumentTrackCommand = New RelayCommand(Sub() RemoveInstrumentTrack(), Function() CanEdit AndAlso SelectedInstrumentTrack IsNot Nothing)
            AddInstrumentDemoNotesCommand = New RelayCommand(Sub() AddInstrumentDemoNotes(), Function() CanEdit AndAlso SelectedInstrumentTrack IsNot Nothing)
            AddMasterEffectCommand = New RelayCommand(Sub() AddMasterEffect(), Function() CanEdit AndAlso SelectedEffectDescriptor IsNot Nothing)
            RemoveMasterEffectCommand = New RelayCommand(Sub() RemoveMasterEffect(), Function() CanEdit AndAlso SelectedMasterEffect IsNot Nothing)

            ' Personalization & layout commands
            ToggleLeftPanelCommand = New RelayCommand(Sub() ShowLeftPanel = Not ShowLeftPanel)
            ToggleRightPanelCommand = New RelayCommand(Sub() ShowRightPanel = Not ShowRightPanel)
            ApplyLayoutPresetCommand = New RelayCommand(Sub(p) ApplyLayoutPreset(TryCast(p, String)))
            SetAccentPresetCommand = New RelayCommand(Sub(p) SetAccentPreset(TryCast(p, String)))
            SetBackdropModeCommand = New RelayCommand(Sub(p) SetBackdropMode(TryCast(p, String)))
            ResetAppearanceCommand = New RelayCommand(Sub() ResetAppearance())
            OpenAppearanceSettingsCommand = New RelayCommand(Sub() OpenAppearanceSettings())
            SetThemeModeCommand = New RelayCommand(Sub(p) SetThemeMode(TryCast(p, String)))
            SetCustomAccentHexCommand = New RelayCommand(Sub(p) SetCustomAccentHex(TryCast(p, String)))
            SetCardCornerRadiusCommand = New RelayCommand(Sub(p) SetCardCornerRadius(TryCast(p, String)))
            SetUiScaleCommand = New RelayCommand(Sub(p) SetUiScale(TryCast(p, String)))

            ExportStemsCommand = New RelayCommand(Sub() ExportStems(), Function() Not String.IsNullOrWhiteSpace(_lastMixPath) AndAlso File.Exists(_lastMixPath))
            ImportHummingWavCommand = New RelayCommand(Sub() ImportHummingWav(), Function() CanEdit AndAlso ActiveLyric IsNot Nothing)
            ShowUndoHistoryCommand = New RelayCommand(Sub() ShowUndoHistory())
            ResetVocalBusCommand = New RelayCommand(Sub() ResetVocalBus(), Function() CanEdit)
            GenerateHarmonyCommand = New RelayCommand(Sub() GenerateHarmony(), Function() CanEdit AndAlso SelectedSinger?.Model IsNot Nothing AndAlso ActiveLyric IsNot Nothing)
            OpenOtoEditorCommand = New RelayCommand(Sub() OpenOtoEditor(), Function() SelectedSinger?.Model IsNot Nothing)
            ExportSubtitleCommand = New RelayCommand(Sub() ExportSubtitle(), Function() ActiveLyric IsNot Nothing AndAlso ActiveLyric.Segments.Count > 0)
            DetectBgmBpmCommand = New AsyncRelayCommand(Function() DetectBgmBpmAsync(), Function() CanEdit AndAlso Not String.IsNullOrWhiteSpace(_project.BgmPath) AndAlso File.Exists(_project.BgmPath), AddressOf ReportError)
            CheckForUpdatesCommand = New AsyncRelayCommand(Function() CheckForUpdatesAsync(), Function() Not IsBusy, AddressOf ReportError)

            _autoSaveTimer = New DispatcherTimer() With {.Interval = TimeSpan.FromSeconds(60)}
            AddHandler _autoSaveTimer.Tick, Sub() TryAutoSave()
            _autoSaveTimer.Start()

            Dim startupUpdateTimer = New DispatcherTimer() With {.Interval = TimeSpan.FromSeconds(3)}
            AddHandler startupUpdateTimer.Tick, Sub()
                                                    startupUpdateTimer.Stop()
                                                    Dim unused = CheckForUpdatesAsync(silent:=True)
                                                End Sub
            startupUpdateTimer.Start()

            _playheadTimer = New DispatcherTimer(DispatcherPriority.Render) With {
                .Interval = TimeSpan.FromMilliseconds(33)
            }
            AddHandler _playheadTimer.Tick, Sub() SyncPlayheadFromPlayback()
            AddHandler _services.Playback.PlaybackStopped, Sub() Dispatch(Sub()
                                                                              _playheadTimer.Stop()
                                                                              IsPlaying = False
                                                                              _playbackSeconds = 0
                                                                          End Sub)

            _services.Plugins.DiscoverAndLoadAll(_pluginHostContext, AddressOf AddLog)
            RefreshPluginCatalogUi()

            LoadProject(_project, Nothing)
            LoadDefaultDictionary()
            OfferRecoveryIfPresent()
            AddLog("info", $"Repository root: {services.Options.RepositoryRoot}")
            AddLog("info", "对象库工程已就绪（VocalB1-beta Pro DAW · C11/AVX2 原生加速 + 插件宿主）。")
        End Sub

        ' ------------------------------------------------------------------
        ' Collections
        ' ------------------------------------------------------------------
        Public ReadOnly Property Lyrics As New ObservableCollection(Of LyricRow)()
        Public ReadOnly Property ParameterSets As New ObservableCollection(Of ParameterSetRow)()
        Public ReadOnly Property Singers As New ObservableCollection(Of SingerRow)()
        Public ReadOnly Property Segments As New ObservableCollection(Of SegmentRow)()
        Public ReadOnly Property LyricUnits As New ObservableCollection(Of LyricUnitRow)()
        Public ReadOnly Property ParameterKeyRows As New ObservableCollection(Of ParameterKeyRow)()
        Public ReadOnly Property Library As New ObservableCollection(Of LibraryEntry)()
        Public ReadOnly Property DictionaryEntries As New ObservableCollection(Of DictionaryEntryRow)()
        Public ReadOnly Property Logs As New ObservableCollection(Of LogEntry)()
        Public ReadOnly Property Voicebanks As New ObservableCollection(Of VoicebankOption)()
        Public ReadOnly Property Languages As New ObservableCollection(Of LanguageRow)()

        Public ReadOnly Property EngineBackends As ObservableCollection(Of EngineBackendItem)
            Get
                Return _engineBackends
            End Get
        End Property

        Public Property SelectedEngineBackend As EngineBackendItem
            Get
                Return _selectedEngineBackend
            End Get
            Set(value As EngineBackendItem)
                If value Is Nothing OrElse Not SetProperty(_selectedEngineBackend, value) Then Return
                _services.SwitchableEngine.ActiveBackend = value.Backend
                Try
                    _services.Options.Save(Path.Combine(_services.Options.RepositoryRoot, "ui", "engine.settings.json"))
                Catch
                End Try
                OnPropertyChanged(NameOf(EngineInfo))
                AddLogFormat("info", "已切换合成后端：{0}", value.Name)
            End Set
        End Property

        Public ReadOnly Property ActivePlaybackPath As String
            Get
                Return _lastMixPath
            End Get
        End Property

        Public Property LivePlaybackSeconds As Double
            Get
                Return _livePlaybackSeconds
            End Get
            Private Set(value As Double)
                SetProperty(_livePlaybackSeconds, value)
            End Set
        End Property

        ' Plugin collections
        Public ReadOnly Property LoadedPlugins As New ObservableCollection(Of PluginRow)()
        Public ReadOnly Property PluginWorkspaceViews As New ObservableCollection(Of WorkspaceViewTabRow)()
        Public ReadOnly Property InstrumentTracks As New ObservableCollection(Of InstrumentTrackRow)()
        Public ReadOnly Property MasterEffects As New ObservableCollection(Of EffectSlotRow)()
        Public ReadOnly Property AvailableInstruments As New ObservableCollection(Of InstrumentDescriptorRow)()
        Public ReadOnly Property AvailableEffects As New ObservableCollection(Of EffectDescriptorRow)()
        Public ReadOnly Property AvailablePluginNodes As New ObservableCollection(Of PluginNodeChoiceRow)()
        Public ReadOnly Property ScoreActions As New ObservableCollection(Of LoadedScoreActionItem)()
        Public ReadOnly Property PluginMenuItems As New ObservableCollection(Of LoadedMenuItem)()

        Public ReadOnly Property NodeKinds As IReadOnlyList(Of NodeKind)
            Get
                Return NodeCatalog.All.Select(Function(d) d.Kind).ToList()
            End Get
        End Property

        Public Property NewNodeKind As NodeKind
            Get
                Return _newNodeKind
            End Get
            Set(value As NodeKind)
                If SetProperty(_newNodeKind, value) Then
                    TryCast(AddNodeCommand, RelayCommand)?.RaiseCanExecuteChanged()
                End If
            End Set
        End Property

        Public ReadOnly Property MathFunctions As IReadOnlyList(Of String) = New String() {
            "sin", "cos", "tan", "asin", "acos", "atan", "abs", "sqrt", "log", "log10", "exp",
            "floor", "ceil", "round", "sign", "negate", "smoothstep", "add", "subtract", "multiply",
            "divide", "pow", "min", "max", "mod", "atan2", "lerp"
        }

        Public ReadOnly Property GlobalVariables As IReadOnlyList(Of String) = New String() {
            "time", "beat", "progress", "pitchHz", "pitch", "vowelIndex", "singerIndex", "singerCount", "frame"
        }

        Public ReadOnly Property BreathOutputs As IReadOnlyList(Of String) = New String() {"gain", "threshold", "apScale", "apMax"}

        Public ReadOnly Property VowelChoices As IReadOnlyList(Of String) = New String() {String.Empty, "a", "i", "u", "e", "o", "n", "-"}

        Public ReadOnly Property VoicebankFields As IReadOnlyList(Of VoicebankFieldRow) =
            VoicebankField.All.Select(Function(f) New VoicebankFieldRow(f)).ToList()

        ' ------------------------------------------------------------------
        ' Commands
        ' ------------------------------------------------------------------
        Public ReadOnly Property NewProjectCommand As ICommand
        Public ReadOnly Property OpenProjectCommand As ICommand
        Public ReadOnly Property SaveProjectCommand As ICommand
        Public ReadOnly Property LoadDemoCommand As ICommand
        Public ReadOnly Property UndoCommand As ICommand
        Public ReadOnly Property RedoCommand As ICommand
        Public ReadOnly Property DeleteSelectionCommand As ICommand
        Public ReadOnly Property ToggleRollModeCommand As ICommand
        Public ReadOnly Property CommitLyricCommand As ICommand
        Public ReadOnly Property ApplyUnitFormantsCommand As ICommand
        Public ReadOnly Property ClearUnitFormantsCommand As ICommand
        Public ReadOnly Property AddLyricCommand As ICommand
        Public ReadOnly Property RemoveLyricCommand As ICommand
        Public ReadOnly Property DuplicateLyricCommand As ICommand
        Public ReadOnly Property ToggleLyricFakeCommand As ICommand
        Public ReadOnly Property AddParameterSetCommand As ICommand
        Public ReadOnly Property RemoveParameterSetCommand As ICommand
        Public ReadOnly Property DuplicateParameterSetCommand As ICommand
        Public ReadOnly Property ToggleParameterFakeCommand As ICommand
        Public ReadOnly Property AddSingerCommand As ICommand
        Public ReadOnly Property RemoveSingerCommand As ICommand
        Public ReadOnly Property DuplicateSingerCommand As ICommand
        Public ReadOnly Property ToggleSingerFakeCommand As ICommand
        Public ReadOnly Property PurgeOrphansCommand As ICommand
        Public ReadOnly Property AddOutputNodeCommand As ICommand
        Public ReadOnly Property AddNodeCommand As ICommand
        Public ReadOnly Property RemoveNodeCommand As ICommand
        Public ReadOnly Property FrameGraphCommand As ICommand
        Public ReadOnly Property RenderCommand As ICommand
        Public ReadOnly Property CancelRenderCommand As ICommand
        Public ReadOnly Property PlayCommand As ICommand
        Public ReadOnly Property StopCommand As ICommand
        Public ReadOnly Property ToggleThemeCommand As ICommand
        Public ReadOnly Property ImportLanguageCommand As ICommand
        Public ReadOnly Property OpenHelpCommand As ICommand
        Public ReadOnly Property ImportBgmCommand As ICommand
        Public ReadOnly Property ClearBgmCommand As ICommand
        Public ReadOnly Property RefreshLibraryCommand As ICommand
        Public ReadOnly Property AddLibraryItemCommand As ICommand
        Public ReadOnly Property ImportDictionaryCommand As ICommand
        Public ReadOnly Property InsertDictionaryEntryCommand As ICommand
        Public ReadOnly Property ExportLyricAssetCommand As ICommand
        Public ReadOnly Property ImportLyricAssetCommand As ICommand
        Public ReadOnly Property ExportParameterAssetCommand As ICommand
        Public ReadOnly Property ImportParameterAssetCommand As ICommand
        Public ReadOnly Property ExportTimbreCommand As ICommand
        Public ReadOnly Property ImportTimbreCommand As ICommand
        Public ReadOnly Property AnalyzeVoicebankCommand As ICommand

        Public ReadOnly Property OpenPluginManagerCommand As ICommand
        Public ReadOnly Property ReloadPluginsCommand As ICommand
        Public ReadOnly Property ImportCommunityPluginCommand As ICommand
        Public ReadOnly Property AddPluginNodeCommand As ICommand
        Public ReadOnly Property RunScoreActionCommand As ICommand
        Public ReadOnly Property OpenPluginToolWindowCommand As ICommand
        Public ReadOnly Property ImportWithPluginCommand As ICommand
        Public ReadOnly Property ExportWithPluginCommand As ICommand
        Public ReadOnly Property AddInstrumentTrackCommand As ICommand
        Public ReadOnly Property RemoveInstrumentTrackCommand As ICommand
        Public ReadOnly Property AddInstrumentDemoNotesCommand As ICommand
        Public ReadOnly Property AddMasterEffectCommand As ICommand
        Public ReadOnly Property RemoveMasterEffectCommand As ICommand

        Public ReadOnly Property ToggleLeftPanelCommand As ICommand
        Public ReadOnly Property ToggleRightPanelCommand As ICommand
        Public ReadOnly Property ApplyLayoutPresetCommand As ICommand
        Public ReadOnly Property SetAccentPresetCommand As ICommand
        Public ReadOnly Property SetBackdropModeCommand As ICommand
        Public ReadOnly Property ResetAppearanceCommand As ICommand
        Public ReadOnly Property OpenAppearanceSettingsCommand As ICommand
        Public ReadOnly Property SetThemeModeCommand As ICommand
        Public ReadOnly Property SetCustomAccentHexCommand As ICommand
        Public ReadOnly Property SetCardCornerRadiusCommand As ICommand
        Public ReadOnly Property SetUiScaleCommand As ICommand
        Public ReadOnly Property ExportStemsCommand As ICommand
        Public ReadOnly Property ImportHummingWavCommand As ICommand
        Public ReadOnly Property ShowUndoHistoryCommand As ICommand
        Public ReadOnly Property ResetVocalBusCommand As ICommand
        Public ReadOnly Property GenerateHarmonyCommand As ICommand
        Public ReadOnly Property OpenOtoEditorCommand As ICommand
        Public ReadOnly Property ExportSubtitleCommand As ICommand
        Public ReadOnly Property DetectBgmBpmCommand As ICommand
        Public ReadOnly Property CheckForUpdatesCommand As ICommand

        Public Property LoopEnabled As Boolean
            Get
                Return _loopEnabled
            End Get
            Set(value As Boolean)
                If SetProperty(_loopEnabled, value) Then SyncWaveOutLoop()
            End Set
        End Property

        Public Property LoopStartBeat As Double
            Get
                Return _loopStartBeat
            End Get
            Set(value As Double)
                If SetProperty(_loopStartBeat, Math.Max(1.0, value)) Then SyncWaveOutLoop()
            End Set
        End Property

        Public Property LoopEndBeat As Double
            Get
                Return _loopEndBeat
            End Get
            Set(value As Double)
                If SetProperty(_loopEndBeat, Math.Max(_loopStartBeat + 0.25, value)) Then SyncWaveOutLoop()
            End Set
        End Property

        Public Property MetronomeEnabled As Boolean
            Get
                Return _metronomeEnabled
            End Get
            Set(value As Boolean)
                If SetProperty(_metronomeEnabled, value) Then
                    _lastMetronomeBeat = -1
                End If
            End Set
        End Property

        Public Property VocalBusEnabled As Boolean
            Get
                EnsureVocalBusModel()
                Return _project.VocalBus.Enabled
            End Get
            Set(value As Boolean)
                EnsureVocalBusModel()
                If _project.VocalBus.Enabled <> value Then
                    _project.VocalBus.Enabled = value
                    SyncVocalBusToEngine()
                    OnPropertyChanged(NameOf(VocalBusEnabled))
                    AddLog("info", If(value, "已开启 C11 人声总线（消齿音/压限/混响）。", "已关闭 C11 人声总线（输出干声）。"))
                End If
            End Set
        End Property

        Public Property VocalBusDeEsser As Double
            Get
                EnsureVocalBusModel()
                Return _project.VocalBus.DeEsser
            End Get
            Set(value As Double)
                EnsureVocalBusModel()
                Dim clamped = Math.Clamp(value, 0.0, 1.0)
                If Math.Abs(_project.VocalBus.DeEsser - clamped) > 0.001 Then
                    _project.VocalBus.DeEsser = clamped
                    SyncVocalBusToEngine()
                    OnPropertyChanged(NameOf(VocalBusDeEsser))
                End If
            End Set
        End Property

        Public Property VocalBusCompressor As Double
            Get
                EnsureVocalBusModel()
                Return _project.VocalBus.Compressor
            End Get
            Set(value As Double)
                EnsureVocalBusModel()
                Dim clamped = Math.Clamp(value, 0.0, 1.0)
                If Math.Abs(_project.VocalBus.Compressor - clamped) > 0.001 Then
                    _project.VocalBus.Compressor = clamped
                    SyncVocalBusToEngine()
                    OnPropertyChanged(NameOf(VocalBusCompressor))
                End If
            End Set
        End Property

        Public Property VocalBusReverbWet As Double
            Get
                EnsureVocalBusModel()
                Return _project.VocalBus.ReverbWet
            End Get
            Set(value As Double)
                EnsureVocalBusModel()
                Dim clamped = Math.Clamp(value, 0.0, 0.65)
                If Math.Abs(_project.VocalBus.ReverbWet - clamped) > 0.001 Then
                    _project.VocalBus.ReverbWet = clamped
                    SyncVocalBusToEngine()
                    OnPropertyChanged(NameOf(VocalBusReverbWet))
                End If
            End Set
        End Property

        Public Property BackgroundWaveform As WaveformData
            Get
                Return _backgroundWaveform
            End Get
            Private Set(value As WaveformData)
                SetProperty(_backgroundWaveform, value)
            End Set
        End Property

        Public Property WaveformStartBeat As Double
            Get
                Return _waveformStartBeat
            End Get
            Private Set(value As Double)
                SetProperty(_waveformStartBeat, value)
            End Set
        End Property

        Public Property WaveformDurationBeats As Double
            Get
                Return _waveformDurationBeats
            End Get
            Private Set(value As Double)
                SetProperty(_waveformDurationBeats, value)
            End Set
        End Property

        Public Property RenderPerfText As String
            Get
                Return _renderPerfText
            End Get
            Private Set(value As String)
                SetProperty(_renderPerfText, value)
            End Set
        End Property

        Public Sub SetLoopRegion(startBeat As Double, endBeat As Double)
            LoopStartBeat = Math.Max(1.0, startBeat)
            LoopEndBeat = Math.Max(LoopStartBeat + 0.25, endBeat)
            LoopEnabled = True
            SyncWaveOutLoop()
            AddLogFormat("info", "已设置循环区间：第 {0:0.##} ~ {1:0.##} 拍。", LoopStartBeat, LoopEndBeat)
        End Sub

        Private Sub EnsureVocalBusModel()
            If _project.VocalBus Is Nothing Then
                _project.VocalBus = New VocalBusSettings()
            End If
        End Sub

        Private Sub SyncVocalBusToEngine()
            EnsureVocalBusModel()
            Dim nc = _services.SwitchableEngine.NativeClient
            nc.EnableVocalBusMastering = _project.VocalBus.Enabled
            nc.VocalBusDeEsser = _project.VocalBus.DeEsser
            nc.VocalBusCompressor = _project.VocalBus.Compressor
            nc.VocalBusReverbWet = _project.VocalBus.ReverbWet
        End Sub

        Private Sub ResetVocalBus()
            EnsureVocalBusModel()
            _project.VocalBus = New VocalBusSettings()
            SyncVocalBusToEngine()
            OnPropertyChanged(NameOf(VocalBusEnabled))
            OnPropertyChanged(NameOf(VocalBusDeEsser))
            OnPropertyChanged(NameOf(VocalBusCompressor))
            OnPropertyChanged(NameOf(VocalBusReverbWet))
            AddLog("info", "已将 C11 人声总线恢复默认参数。")
        End Sub

        Private Sub SyncWaveOutLoop()
            Dim wo = TryCast(_services.Playback, WaveOutPlayback)
            If wo Is Nothing Then Return
            Dim secPerBeat = 60.0 / Math.Max(1.0, _project.Bpm)
            Dim sSec = Math.Max(0.0, (_loopStartBeat - 1.0) * secPerBeat)
            Dim eSec = Math.Max(sSec + 0.05, (_loopEndBeat - 1.0) * secPerBeat)
            wo.SetLoop(_loopEnabled, sSec, eSec)
        End Sub

        Private _customAccentHexInput As String = String.Empty

        Public Property CustomAccentHexInput As String
            Get
                Return If(String.IsNullOrEmpty(_customAccentHexInput), _preferences.CustomAccentHex, _customAccentHexInput)
            End Get
            Set(value As String)
                SetProperty(_customAccentHexInput, If(value, String.Empty))
            End Set
        End Property

        Public ReadOnly Property UiScale As Double
            Get
                Return _preferences.UiScale
            End Get
        End Property

        Public ReadOnly Property CurrentThemeModeLabel As String
            Get
                Dim label As String
                Select Case _preferences.ThemeMode
                    Case "Dark" : label = LanguageService.Translate("深邃曜石暗")
                    Case "Light" : label = LanguageService.Translate("护眼冷灰浅")
                    Case Else : label = LanguageService.TranslateFormat("跟随系统（当前：{0}）", LanguageService.Translate(If(ThemeManager.IsLight, "浅色", "深色")))
                End Select
                Return LanguageService.TranslateFormat("当前主题：{0}", label)
            End Get
        End Property

        Public ReadOnly Property Preferences As UiPreferences
            Get
                Return _preferences
            End Get
        End Property

        Public Property ShowLeftPanel As Boolean
            Get
                Return _preferences.ShowLeftPanel
            End Get
            Set(value As Boolean)
                If _preferences.ShowLeftPanel = value Then Return
                _preferences.ShowLeftPanel = value
                _preferences.Save()
                OnPropertyChanged(NameOf(ShowLeftPanel))
                RaiseEvent LayoutChanged(Me, EventArgs.Empty)
            End Set
        End Property

        Public Property ShowRightPanel As Boolean
            Get
                Return _preferences.ShowRightPanel
            End Get
            Set(value As Boolean)
                If _preferences.ShowRightPanel = value Then Return
                _preferences.ShowRightPanel = value
                _preferences.Save()
                OnPropertyChanged(NameOf(ShowRightPanel))
                RaiseEvent LayoutChanged(Me, EventArgs.Empty)
            End Set
        End Property

        Public Property MotionEnabled As Boolean
            Get
                Return _preferences.MotionEnabled
            End Get
            Set(value As Boolean)
                If _preferences.MotionEnabled = value Then Return
                _preferences.MotionEnabled = value
                MotionHelper.Enabled = value
                _preferences.Save()
                OnPropertyChanged(NameOf(MotionEnabled))
            End Set
        End Property

        Public ReadOnly Property CurrentAccentLabel As String
            Get
                If Not String.IsNullOrWhiteSpace(_preferences.CustomAccentHex) Then
                    Return LanguageService.TranslateFormat("当前强调色：自定义 {0}", _preferences.CustomAccentHex)
                End If
                Dim label As String
                Select Case _preferences.AccentPreset
                    Case "CyberViolet" : label = LanguageService.Translate("青紫赛博")
                    Case "StudioAmber" : label = LanguageService.Translate("暖琥珀")
                    Case "Graphite" : label = LanguageService.Translate("极简石墨")
                    Case Else : label = LanguageService.Translate("冰蓝深空")
                End Select
                Return LanguageService.TranslateFormat("当前强调色：{0}", label)
            End Get
        End Property

        Public ReadOnly Property CurrentBackdropLabel As String
            Get
                Dim label As String
                Select Case _preferences.BackdropMode
                    Case "Acrylic" : label = "Acrylic"
                    Case "Solid" : label = LanguageService.Translate("纯色")
                    Case Else : label = "Mica Alt"
                End Select
                Return LanguageService.TranslateFormat("当前窗口材质：{0}", label)
            End Get
        End Property

        ' ------------------------------------------------------------------
        ' Plugin Properties
        ' ------------------------------------------------------------------
        Public ReadOnly Property PluginsDirectoryText As String
            Get
                Return _services.Plugins.PluginsDirectory
            End Get
        End Property

        Public ReadOnly Property PluginsButtonText As String
            Get
                Dim activeCount = _services.Plugins.Entries.Where(Function(e) e.IsLoaded).Count()
                Return LanguageService.TranslateFormat("插件 ({0})", activeCount)
            End Get
        End Property

        Public Property SelectedInstrumentTrack As InstrumentTrackRow
            Get
                Return _selectedInstrumentTrack
            End Get
            Set(value As InstrumentTrackRow)
                If Not SetProperty(_selectedInstrumentTrack, value) Then Return
                TryCast(RemoveInstrumentTrackCommand, RelayCommand)?.RaiseCanExecuteChanged()
                TryCast(AddInstrumentDemoNotesCommand, RelayCommand)?.RaiseCanExecuteChanged()
                RefreshActiveInstrumentEditor()
            End Set
        End Property

        Public Property SelectedMasterEffect As EffectSlotRow
            Get
                Return _selectedMasterEffect
            End Get
            Set(value As EffectSlotRow)
                If Not SetProperty(_selectedMasterEffect, value) Then Return
                TryCast(RemoveMasterEffectCommand, RelayCommand)?.RaiseCanExecuteChanged()
                RefreshActiveEffectEditor()
            End Set
        End Property

        Public Property SelectedPluginWorkspaceView As WorkspaceViewTabRow
            Get
                Return _selectedPluginWorkspaceView
            End Get
            Set(value As WorkspaceViewTabRow)
                SetProperty(_selectedPluginWorkspaceView, value)
            End Set
        End Property

        Public Property SelectedInstrumentDescriptor As InstrumentDescriptorRow
            Get
                Return _selectedInstrumentDescriptor
            End Get
            Set(value As InstrumentDescriptorRow)
                If SetProperty(_selectedInstrumentDescriptor, value) Then
                    TryCast(AddInstrumentTrackCommand, RelayCommand)?.RaiseCanExecuteChanged()
                End If
            End Set
        End Property

        Public Property SelectedEffectDescriptor As EffectDescriptorRow
            Get
                Return _selectedEffectDescriptor
            End Get
            Set(value As EffectDescriptorRow)
                If SetProperty(_selectedEffectDescriptor, value) Then
                    TryCast(AddMasterEffectCommand, RelayCommand)?.RaiseCanExecuteChanged()
                End If
            End Set
        End Property

        Public Property SelectedPluginNodeChoice As PluginNodeChoiceRow
            Get
                Return _selectedPluginNodeChoice
            End Get
            Set(value As PluginNodeChoiceRow)
                If SetProperty(_selectedPluginNodeChoice, value) Then
                    TryCast(AddPluginNodeCommand, RelayCommand)?.RaiseCanExecuteChanged()
                End If
            End Set
        End Property

        Public Property ActiveInstrumentEditor As FrameworkElement
            Get
                Return _activeInstrumentEditor
            End Get
            Private Set(value As FrameworkElement)
                SetProperty(_activeInstrumentEditor, value)
            End Set
        End Property

        Public Property ActiveEffectEditor As FrameworkElement
            Get
                Return _activeEffectEditor
            End Get
            Private Set(value As FrameworkElement)
                SetProperty(_activeEffectEditor, value)
            End Set
        End Property

        ' ------------------------------------------------------------------
        ' Project state
        ' ------------------------------------------------------------------
        Public ReadOnly Property CanEdit As Boolean
            Get
                Return Not _project.IsLegacyReadOnly
            End Get
        End Property

        Public ReadOnly Property IsLegacyReadOnly As Boolean
            Get
                Return _project.IsLegacyReadOnly
            End Get
        End Property

        Public ReadOnly Property ProjectPathText As String
            Get
                Return If(_projectPath, LanguageService.Translate("（未保存）"))
            End Get
        End Property

        Public Property Bpm As Double
            Get
                Return _project.Bpm
            End Get
            Set(value As Double)
                If Not CanEdit OrElse Math.Abs(_project.Bpm - value) < 0.000000001 OrElse value <= 0 Then Return
                PushUndo()
                _project.Bpm = value
                OnPropertyChanged()
                OnPropertyChanged(NameOf(BgmDurationBeats))
                _rollRevision += 1
                OnPropertyChanged(NameOf(RollRevision))
                _pluginHostContext.RaiseProjectChanged()
            End Set
        End Property

        Public Property BeatsPerBar As Integer
            Get
                Return _project.BeatsPerBar
            End Get
            Set(value As Integer)
                If Not CanEdit OrElse _project.BeatsPerBar = value OrElse value <= 0 Then Return
                PushUndo()
                _project.BeatsPerBar = value
                OnPropertyChanged()
                _rollRevision += 1
                OnPropertyChanged(NameOf(RollRevision))
            End Set
        End Property

        Public Property BeatUnit As Integer
            Get
                Return _project.BeatUnit
            End Get
            Set(value As Integer)
                If Not CanEdit OrElse _project.BeatUnit = value OrElse value <= 0 Then Return
                PushUndo()
                _project.BeatUnit = value
                OnPropertyChanged()
            End Set
        End Property

        Public Property IsBusy As Boolean
            Get
                Return _isBusy
            End Get
            Private Set(value As Boolean)
                If Not SetProperty(_isBusy, value) Then Return
                TryCast(RenderCommand, AsyncRelayCommand)?.RaiseCanExecuteChanged()
                TryCast(CancelRenderCommand, RelayCommand)?.RaiseCanExecuteChanged()
                TryCast(AnalyzeVoicebankCommand, AsyncRelayCommand)?.RaiseCanExecuteChanged()
            End Set
        End Property

        Public Property IsPlaying As Boolean
            Get
                Return _isPlaying
            End Get
            Private Set(value As Boolean)
                SetProperty(_isPlaying, value)
            End Set
        End Property

        Public Property IsAnalyzingVoicebank As Boolean
            Get
                Return _isAnalyzingVoicebank
            End Get
            Private Set(value As Boolean)
                SetProperty(_isAnalyzingVoicebank, value)
            End Set
        End Property

        Public Property AnalysisProgress As Double
            Get
                Return _analysisProgress
            End Get
            Private Set(value As Double)
                SetProperty(_analysisProgress, Math.Clamp(value, 0.0, 1.0))
            End Set
        End Property

        Public Property AnalysisBankName As String
            Get
                Return _analysisBankName
            End Get
            Private Set(value As String)
                SetProperty(_analysisBankName, value)
            End Set
        End Property

        Public Property AnalysisCurrentSample As String
            Get
                Return _analysisCurrentSample
            End Get
            Private Set(value As String)
                SetProperty(_analysisCurrentSample, value)
            End Set
        End Property

        Public Property StatusText As String
            Get
                Return If(_statusFormat Is Nothing,
                    LanguageService.Translate(_statusText),
                    LanguageService.TranslateFormat(_statusFormat, If(_statusArgs, Array.Empty(Of Object)())))
            End Get
            Set(value As String)
                Dim hadFormat = (_statusFormat IsNot Nothing)
                _statusFormat = Nothing
                _statusArgs = Nothing
                If hadFormat OrElse Not String.Equals(_statusText, value, StringComparison.Ordinal) Then
                    _statusText = value
                    OnPropertyChanged()
                End If
            End Set
        End Property

        Private Sub SetStatus(format As String, ParamArray args As Object())
            _statusFormat = format
            _statusArgs = args
            OnPropertyChanged(NameOf(StatusText))
        End Sub

        Public Property PreviewInfo As String
            Get
                Return If(_previewFormat Is Nothing,
                    LanguageService.Translate(_previewInfo),
                    LanguageService.TranslateFormat(_previewFormat, If(_previewArgs, Array.Empty(Of Object)())))
            End Get
            Private Set(value As String)
                Dim hadFormat = (_previewFormat IsNot Nothing)
                _previewFormat = Nothing
                _previewArgs = Nothing
                If hadFormat OrElse Not String.Equals(_previewInfo, value, StringComparison.Ordinal) Then
                    _previewInfo = value
                    OnPropertyChanged()
                End If
            End Set
        End Property

        Private Sub SetPreviewInfo(format As String, ParamArray args As Object())
            _previewFormat = format
            _previewArgs = args
            OnPropertyChanged(NameOf(PreviewInfo))
        End Sub

        Public ReadOnly Property AppVersionText As String
            Get
                Return String.Empty
            End Get
        End Property

        Public ReadOnly Property EngineInfo As String
            Get
                Return _services.SwitchableEngine.ActiveEngineDisplay
            End Get
        End Property

        Private Shared Function ReadAppVersion(repositoryRoot As String) As String
            Try
                Dim p = Path.Combine(repositoryRoot, "VERSION")
                If File.Exists(p) Then
                    Dim txt = File.ReadAllText(p).Trim()
                    If txt.Length > 0 Then Return txt
                End If
            Catch ex As IOException
            Catch ex As UnauthorizedAccessException
            End Try

            Dim ver = GetType(MainViewModel).Assembly.GetName().Version
            Return If(ver Is Nothing, "0.0.0", $"{ver.Major}.{ver.Minor}.{ver.Build}")
        End Function

        Public ReadOnly Property ThemeToggleText As String
            Get
                Return LanguageService.Translate(If(_isLightTheme, "深色模式", "浅色模式"))
            End Get
        End Property

        ' ------------------------------------------------------------------
        ' Selection: lyrics / parameters / singers
        ' ------------------------------------------------------------------
        Public Property SelectedLyric As LyricRow
            Get
                Return _selectedLyric
            End Get
            Set(value As LyricRow)
                If _syncingRows Then
                    _selectedLyric = value
                    Return
                End If
                If Not SetProperty(_selectedLyric, value) Then Return
                OnPropertyChanged(NameOf(ActiveLyric))
                SyncLyricInput()
                RefreshSegments()
                RefreshLyricUnits()
                TryCast(CommitLyricCommand, RelayCommand)?.RaiseCanExecuteChanged()
                TryCast(RemoveLyricCommand, RelayCommand)?.RaiseCanExecuteChanged()
                TryCast(DuplicateLyricCommand, RelayCommand)?.RaiseCanExecuteChanged()
                TryCast(ToggleLyricFakeCommand, RelayCommand)?.RaiseCanExecuteChanged()
                TryCast(ExportLyricAssetCommand, RelayCommand)?.RaiseCanExecuteChanged()
                _pluginHostContext.RaiseSelectionChanged()
            End Set
        End Property

        Public Property SelectedParameterSet As ParameterSetRow
            Get
                Return _selectedParameterSet
            End Get
            Set(value As ParameterSetRow)
                If _syncingRows Then
                    _selectedParameterSet = value
                    Return
                End If
                If Not SetProperty(_selectedParameterSet, value) Then Return
                OnPropertyChanged(NameOf(ActiveParameterSet))
                OnPropertyChanged(NameOf(GraphOwnerText))
                OnPropertyChanged(NameOf(ActiveGraph))
                OnPropertyChanged(NameOf(BaseValue))
                OnPropertyChanged(NameOf(IsBaseEditable))
                RefreshParameterKeys()
                ResetNodeSelection()
                RaiseSelectionCommands()
                _pluginHostContext.RaiseSelectionChanged()
            End Set
        End Property

        Public Property SelectedSinger As SingerRow
            Get
                Return _selectedSinger
            End Get
            Set(value As SingerRow)
                If _syncingRows Then
                    _selectedSinger = value
                    Return
                End If
                If Not SetProperty(_selectedSinger, value) Then Return
                Dim model = value?.Model
                If model IsNot Nothing Then
                    Dim foundLyric = Lyrics.FirstOrDefault(Function(r) r.Id = model.LyricId)
                    If foundLyric IsNot Nothing Then _selectedLyric = foundLyric
                    Dim foundParam = ParameterSets.FirstOrDefault(Function(r) r.Id = model.ParameterSetId)
                    If foundParam IsNot Nothing Then _selectedParameterSet = foundParam
                    OnPropertyChanged(NameOf(SelectedLyric))
                    OnPropertyChanged(NameOf(SelectedParameterSet))
                    OnPropertyChanged(NameOf(ActiveLyric))
                    OnPropertyChanged(NameOf(ActiveParameterSet))
                    OnPropertyChanged(NameOf(SelectedSingerVoicebank))
                    OnPropertyChanged(NameOf(SelectedSingerLyric))
                    OnPropertyChanged(NameOf(SelectedSingerParameter))
                    OnPropertyChanged(NameOf(GraphOwnerText))
                    OnPropertyChanged(NameOf(ActiveGraph))
                    RefreshSegments()
                    RefreshLyricUnits()
                    RefreshParameterKeys()
                    ResetNodeSelection()
                    SyncLyricInput()
                End If
                OnPropertyChanged(NameOf(GraphOwnerText))
                OnPropertyChanged(NameOf(ActiveGraph))
                OnPropertyChanged(NameOf(BaseValue))
                OnPropertyChanged(NameOf(IsBaseEditable))
                RaiseSelectionCommands()
                _pluginHostContext.RaiseSelectionChanged()
            End Set
        End Property

        Public ReadOnly Property ActiveLyric As LyricDocument
            Get
                If _selectedSinger IsNot Nothing AndAlso _selectedSinger.Model.LyricId IsNot Nothing Then
                    Return _project.FindLyric(_selectedSinger.Model.LyricId)
                End If
                Return _selectedLyric?.Model
            End Get
        End Property

        Public ReadOnly Property ActiveParameterSet As ParameterSet
            Get
                If _selectedSinger IsNot Nothing AndAlso _selectedSinger.Model.ParameterSetId IsNot Nothing Then
                    Return _project.FindParameterSet(_selectedSinger.Model.ParameterSetId)
                End If
                Return _selectedParameterSet?.Model
            End Get
        End Property

        Public Property SelectedSingerVoicebank As String
            Get
                Return If(_selectedSinger?.Model.LibraryRoot, String.Empty)
            End Get
            Set(value As String)
                If _selectedSinger Is Nothing OrElse Not CanEdit OrElse _selectedSinger.Model.LibraryRoot = value Then Return
                PushUndo()
                If Not Voicebanks.Any(Function(v) String.Equals(v.Path, value, StringComparison.OrdinalIgnoreCase)) Then
                    Voicebanks.Insert(0, New VoicebankOption(Path.GetFileName(value.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), value))
                End If
                _selectedSinger.Model.LibraryRoot = value
                _selectedSinger.Refresh()
                RefreshLibrary()
                OnPropertyChanged(NameOf(SelectedSingerVoicebank))
                Dim lyric = _project.FindLyric(_selectedSinger.Model.LyricId)
                If lyric IsNot Nothing Then
                    Dim ignored = AnalyzeVoicebankThenReportAsync(_selectedSinger.Model, lyric)
                End If
            End Set
        End Property

        Public Property SelectedSingerLyric As LyricRow
            Get
                Return Lyrics.FirstOrDefault(Function(r) r.Id = _selectedSinger?.Model.LyricId)
            End Get
            Set(value As LyricRow)
                If _selectedSinger Is Nothing OrElse Not CanEdit OrElse value Is Nothing Then Return
                PushUndo()
                For Each other In _project.Singers.Where(Function(s) s.Id <> _selectedSinger.Id)
                    If other.LyricId = value.Id Then other.LyricId = Nothing
                Next
                _selectedSinger.Model.LyricId = value.Id
                _selectedSinger.Refresh()
                _selectedLyric = value
                OnPropertyChanged(NameOf(SelectedSingerLyric))
                OnPropertyChanged(NameOf(SelectedLyric))
                RefreshSegments()
                RefreshLyricUnits()
                Dim ignored = AnalyzeVoicebankThenReportAsync(_selectedSinger.Model, value.Model)
                _pluginHostContext.RaiseProjectChanged()
            End Set
        End Property

        Public Property SelectedSingerParameter As ParameterSetRow
            Get
                Return ParameterSets.FirstOrDefault(Function(r) r.Id = _selectedSinger?.Model.ParameterSetId)
            End Get
            Set(value As ParameterSetRow)
                If _selectedSinger Is Nothing OrElse Not CanEdit OrElse value Is Nothing Then Return
                PushUndo()
                _selectedSinger.Model.ParameterSetId = value.Id
                _selectedSinger.Refresh()
                _selectedParameterSet = value
                OnPropertyChanged(NameOf(SelectedSingerParameter))
                OnPropertyChanged(NameOf(SelectedParameterSet))
                OnPropertyChanged(NameOf(ActiveGraph))
                RefreshParameterKeys()
                ResetNodeSelection()
                _pluginHostContext.RaiseProjectChanged()
            End Set
        End Property

        Public Property EditSingerGraph As Boolean
            Get
                Return _editSingerGraph
            End Get
            Set(value As Boolean)
                If Not SetProperty(_editSingerGraph, value) Then Return
                OnPropertyChanged(NameOf(GraphOwnerText))
                OnPropertyChanged(NameOf(ActiveGraph))
                OnPropertyChanged(NameOf(BaseValue))
                RefreshParameterKeys()
                ResetNodeSelection()
            End Set
        End Property

        Public ReadOnly Property ActiveGraph As ParameterNodeGraph
            Get
                Return If(_editSingerGraph, _selectedSinger?.Model.Graph, ActiveParameterSet?.Graph)
            End Get
        End Property

        Public ReadOnly Property GraphOwnerText As String
            Get
                Return If(_editSingerGraph,
                    LanguageService.TranslateFormat("歌手「{0}」的叠加节点图", If(_selectedSinger?.Name, LanguageService.Translate("未选择"))),
                    LanguageService.TranslateFormat("共享参数「{0}」的节点图", If(ActiveParameterSet?.Name, LanguageService.Translate("未选择"))))
            End Get
        End Property

        Public ReadOnly Property GraphRevision As Integer
            Get
                Return _graphRevision
            End Get
        End Property

        Public ReadOnly Property FrameRevision As Integer
            Get
                Return _frameRevision
            End Get
        End Property

        ' ------------------------------------------------------------------
        ' Lyric editor
        ' ------------------------------------------------------------------
        Public Property LyricInput As String
            Get
                Return _lyricInput
            End Get
            Set(value As String)
                SetProperty(_lyricInput, value)
            End Set
        End Property

        Public Property LyricStatus As String
            Get
                Return If(_lyricStatusFormat Is Nothing,
                    LanguageService.Translate(_lyricStatus),
                    LanguageService.TranslateFormat(_lyricStatusFormat, If(_lyricStatusArgs, Array.Empty(Of Object)())))
            End Get
            Set(value As String)
                Dim hadFormat = (_lyricStatusFormat IsNot Nothing)
                _lyricStatusFormat = Nothing
                _lyricStatusArgs = Nothing
                If hadFormat OrElse Not String.Equals(_lyricStatus, value, StringComparison.Ordinal) Then
                    _lyricStatus = value
                    OnPropertyChanged()
                End If
            End Set
        End Property

        Private Sub SetLyricStatus(format As String, ParamArray args As Object())
            _lyricStatusFormat = format
            _lyricStatusArgs = args
            OnPropertyChanged(NameOf(LyricStatus))
        End Sub

        Public Property SelectedSegment As SegmentRow
            Get
                Return _selectedSegment
            End Get
            Set(value As SegmentRow)
                If _syncingRows Then
                    _selectedSegment = value
                    Return
                End If
                If Not SetProperty(_selectedSegment, value) Then Return
                Dim index As Integer? = If(value Is Nothing, CType(Nothing, Integer?), Segments.IndexOf(value))
                If Not Nullable.Equals(_selectedNoteIndex, index) Then
                    _selectedNoteIndex = index
                    OnPropertyChanged(NameOf(SelectedNoteIndex))
                End If
                TryCast(DeleteSelectionCommand, RelayCommand)?.RaiseCanExecuteChanged()
            End Set
        End Property

        Public Property SelectedUnit As LyricUnitRow
            Get
                Return _selectedUnit
            End Get
            Set(value As LyricUnitRow)
                If _syncingRows Then
                    _selectedUnit = value
                    Return
                End If
                If Not SetProperty(_selectedUnit, value) Then Return
                OnPropertyChanged(NameOf(UnitVowel))
                OnPropertyChanged(NameOf(UnitFormantText))
                OnPropertyChanged(NameOf(UnitFormantInfo))
                OnPropertyChanged(NameOf(UnitFormantValues))
                OnPropertyChanged(NameOf(UnitFormantHint))
                OnPropertyChanged(NameOf(UnitUsesAbsoluteAudio))
                _unitFormantText = If(value IsNot Nothing AndAlso value.Model.FormantHz IsNot Nothing AndAlso value.Model.FormantHz.Length = 7,
                    String.Join(", ", value.Model.FormantHz.Select(Function(v) v.ToString("0"))),
                    String.Empty)
                OnPropertyChanged(NameOf(UnitFormantText))
            End Set
        End Property

        Public Property UnitVowel As String
            Get
                Return If(_selectedUnit?.Model.Vowel, "a")
            End Get
            Set(value As String)
                If _selectedUnit Is Nothing OrElse Not CanEdit OrElse String.IsNullOrWhiteSpace(value) Then Return
                PushUndo()
                _selectedUnit.Model.Vowel = value
                Dim segment = ActiveLyric?.Segments.FirstOrDefault(Function(s) s.Id = _selectedUnit.Model.SegmentId)
                If segment IsNot Nothing Then segment.Vowel = value
                _selectedUnit.Refresh()
                RefreshSegments()
                OnPropertyChanged()
                OnPropertyChanged(NameOf(UnitFormantInfo))
                OnPropertyChanged(NameOf(UnitFormantValues))
                OnPropertyChanged(NameOf(UnitFormantHint))
            End Set
        End Property

        Public Property UnitFormantText As String
            Get
                Return _unitFormantText
            End Get
            Set(value As String)
                SetProperty(_unitFormantText, value)
            End Set
        End Property

        Public Property UnitUsesAbsoluteAudio As Boolean
            Get
                Return If(_selectedUnit IsNot Nothing, _selectedUnit.Model.PreferAbsoluteAudio, False)
            End Get
            Set(value As Boolean)
                If _selectedUnit Is Nothing OrElse Not CanEdit OrElse _selectedUnit.Model.PreferAbsoluteAudio = value Then Return
                PushUndo()
                _selectedUnit.Model.PreferAbsoluteAudio = value
                Dim segment = ActiveLyric?.Segments.FirstOrDefault(Function(s) s.Id = _selectedUnit.Model.SegmentId)
                If segment IsNot Nothing Then segment.PreferAbsoluteAudio = value
                _selectedUnit.Refresh()
                OnPropertyChanged()
                AddLog("info", If(value, "该音节改为绝对样本路径。", "该音节改为声库解析。"))
            End Set
        End Property

        Public ReadOnly Property UnitFormantInfo As String
            Get
                If _selectedUnit Is Nothing Then Return LanguageService.Translate("选择一个音节查看共振峰。")

                If _selectedUnit.Model.FormantHz IsNot Nothing AndAlso _selectedUnit.Model.FormantHz.Length = 7 Then
                    Return LanguageService.TranslateFormat("{0}：{1} Hz", LanguageService.Translate("手动目标"),
                        String.Join(" / ", _selectedUnit.Model.FormantHz.Select(Function(v) v.ToString("0"))))
                End If

                Try
                    Dim profile = VoicebankFormantProfile.Load(_selectedSinger?.Model.LibraryRoot)
                    Dim vals = profile.Resolve(String.Empty, _selectedUnit.Model.PhonemeLabel)
                    Return LanguageService.TranslateFormat("{0}：{1} Hz", LanguageService.Translate("声库实测"),
                        String.Join(" / ", vals.Select(Function(v) v.ToString("0"))))
                Catch ex As StageException
                    Return ex.Message
                End Try
            End Get
        End Property

        Public ReadOnly Property UnitFormantValues As IReadOnlyList(Of Double)
            Get
                If _selectedUnit Is Nothing Then Return Array.Empty(Of Double)()
                If _selectedUnit.Model.FormantHz IsNot Nothing AndAlso _selectedUnit.Model.FormantHz.Length = 7 Then
                    Return _selectedUnit.Model.FormantHz
                End If
                Try
                    Dim profile = VoicebankFormantProfile.Load(_selectedSinger?.Model.LibraryRoot)
                    Return profile.Resolve(String.Empty, _selectedUnit.Model.PhonemeLabel)
                Catch ex As StageException
                    Return Array.Empty(Of Double)()
                End Try
            End Get
        End Property

        Public ReadOnly Property UnitFormantHint As String
            Get
                If _selectedUnit IsNot Nothing AndAlso _selectedUnit.Model.FormantHz IsNot Nothing AndAlso _selectedUnit.Model.FormantHz.Length = 7 Then
                    Return LanguageService.Translate("手动目标")
                End If
                Return If(_selectedUnit Is Nothing, LanguageService.Translate("未选择音节"), LanguageService.Translate("声库实测（自动）"))
            End Get
        End Property

        Public Property RollMode As PianoRollMode
            Get
                Return _rollMode
            End Get
            Private Set(value As PianoRollMode)
                If SetProperty(_rollMode, value) Then OnPropertyChanged(NameOf(RollModeText))
            End Set
        End Property

        Public ReadOnly Property RollModeText As String
            Get
                Return If(RollMode = PianoRollMode.Notes,
                    LanguageService.Translate("模式：音块（右键加块）"),
                    LanguageService.Translate("模式：音高（右键画笔）"))
            End Get
        End Property

        Public Property IsPencil As Boolean
            Get
                Return _isPencil
            End Get
            Set(value As Boolean)
                SetProperty(_isPencil, value)
            End Set
        End Property

        Public Property GridDivisionIndex As Integer
            Get
                Return _gridDivisionIndex
            End Get
            Set(value As Integer)
                If SetProperty(_gridDivisionIndex, value) Then OnPropertyChanged(NameOf(GridDivision))
            End Set
        End Property

        Public ReadOnly Property GridDivision As Integer
            Get
                Select Case _gridDivisionIndex
                    Case 1 : Return 8
                    Case 2 : Return 12
                    Case 3 : Return 16
                    Case 4 : Return 32
                    Case Else : Return 0
                End Select
            End Get
        End Property

        Public ReadOnly Property RollRevision As Integer
            Get
                Return _rollRevision
            End Get
        End Property

        Public Property SelectedNoteIndex As Integer?
            Get
                Return _selectedNoteIndex
            End Get
            Set(value As Integer?)
                If Not SetProperty(_selectedNoteIndex, value) Then Return
                If _syncingRows Then Return
                If value.HasValue AndAlso value.Value >= 0 AndAlso value.Value < Segments.Count Then
                    _selectedSegment = Segments(value.Value)
                Else
                    _selectedSegment = Nothing
                End If
                OnPropertyChanged(NameOf(SelectedSegment))
            End Set
        End Property

        Public Property SelectedPitchIndex As Integer?
            Get
                Return _selectedPitchIndex
            End Get
            Set(value As Integer?)
                SetProperty(_selectedPitchIndex, value)
            End Set
        End Property

        Public Property PlayheadBeat As Double?
            Get
                Return _playheadBeat
            End Get
            Set(value As Double?)
                SetProperty(_playheadBeat, value)
            End Set
        End Property

        Public ReadOnly Property HasSelectedSegment As Boolean
            Get
                Return _selectedSegment IsNot Nothing
            End Get
        End Property

        Public ReadOnly Property HasBgm As Boolean
            Get
                Return Not String.IsNullOrWhiteSpace(_project.BgmPath)
            End Get
        End Property

        Public ReadOnly Property BgmPath As String
            Get
                Return _project.BgmPath
            End Get
        End Property

        Public ReadOnly Property BgmName As String
            Get
                Return If(HasBgm,
                    If(Path.GetFileName(_project.BgmPath), LanguageService.Translate("未导入")),
                    LanguageService.Translate("未导入"))
            End Get
        End Property

        Public Property BgmStartBeat As Double
            Get
                Return _project.BgmStartBeat
            End Get
            Set(value As Double)
                If Not CanEdit OrElse Math.Abs(_project.BgmStartBeat - value) < 0.000000001 Then Return
                PushUndo()
                _project.BgmStartBeat = Math.Max(0.0, value)
                _bgmMixKey = Nothing
                OnPropertyChanged()
            End Set
        End Property

        Public ReadOnly Property BgmDurationBeats As Double
            Get
                If Not HasBgm OrElse Not File.Exists(_project.BgmPath) Then Return 0
                Try
                    Dim info = WavReader.ReadInfo(_project.BgmPath)
                    Return info.DurationSeconds * _project.Bpm / 60.0
                Catch ex As Exception
                    AddLog("warn", LanguageService.TranslateFormat("读取 BGM 失败：{0}", ex.Message))
                    Return 0
                End Try
            End Get
        End Property

        Public Sub AddNoteAt(beat As Double, semitone As Integer)
            CreateSegmentAt(beat, beat + 1.0, semitone)
        End Sub

        Public Sub DrawNoteAt(beatStart As Double, beatEnd As Double, semitone As Integer)
            CreateSegmentAt(beatStart, Math.Max(beatStart + 0.25, beatEnd), semitone)
        End Sub

        Public Sub OnRollEdited()
            If ActiveLyric Is Nothing Then Return
            LyricPhraseComposer.SyncWithSegments(ActiveLyric.Phrase, ActiveLyric)
            _rollRevision += 1
            OnPropertyChanged(NameOf(RollRevision))
            RefreshSegments()
            RefreshLyricUnits()
            AddLog("info", "Piano roll edit committed; lyric units synchronized.")
            _pluginHostContext.RaiseProjectChanged()
        End Sub

        Public Sub SeekToBeat(beat As Double)
            Dim wo = TryCast(_services.Playback, WaveOutPlayback)
            If wo IsNot Nothing AndAlso IsPlaying Then
                Dim sec = Math.Max(0.0, (beat - 1.0) * 60.0 / Math.Max(1.0, _project.Bpm))
                wo.Seek(TimeSpan.FromSeconds(sec))
                LivePlaybackSeconds = sec
            ElseIf IsPlaying OrElse _services.Playback.IsPlaying Then
                StopPlayback()
            End If
            PlayheadBeat = beat
        End Sub

        ' ------------------------------------------------------------------
        ' Parameter editor
        ' ------------------------------------------------------------------
        Public Property SelectedParameterKey As ParameterKeyRow
            Get
                Return _selectedParameterKey
            End Get
            Set(value As ParameterKeyRow)
                If _syncingRows Then
                    _selectedParameterKey = value
                    Return
                End If
                If Not SetProperty(_selectedParameterKey, value) Then Return
                OnPropertyChanged(NameOf(BaseValue))
                OnPropertyChanged(NameOf(IsBaseEditable))
                SelectOutputNodeFor(value)
            End Set
        End Property

        Public Property SelectedNode As ParameterNode
            Get
                Return _selectedNode
            End Get
            Set(value As ParameterNode)
                If _syncingRows Then
                    _selectedNode = value
                    Return
                End If
                If Not SetProperty(_selectedNode, value) Then Return
                _selectedNodeRow = If(value Is Nothing OrElse ActiveGraph Is Nothing,
                    Nothing,
                    New NodeRow(value, ActiveGraph, AddressOf OnNodeChanged))
                OnPropertyChanged(NameOf(SelectedNodeRow))
                TryCast(RemoveNodeCommand, RelayCommand)?.RaiseCanExecuteChanged()
            End Set
        End Property

        Public ReadOnly Property SelectedNodeRow As NodeRow
            Get
                Return _selectedNodeRow
            End Get
        End Property

        Public ReadOnly Property IsBaseEditable As Boolean
            Get
                Return _selectedParameterKey IsNot Nothing AndAlso Not _selectedParameterKey.Definition.IsFormant
            End Get
        End Property

        Public Property BaseValue As Double
            Get
                If ActiveParameterSet IsNot Nothing AndAlso _selectedParameterKey IsNot Nothing Then
                    Return ActiveParameterSet.GetBase(_selectedParameterKey.Key)
                End If
                Return 0
            End Get
            Set(value As Double)
                If Not CanEdit OrElse Not IsBaseEditable OrElse ActiveParameterSet Is Nothing OrElse _selectedParameterKey Is Nothing Then Return
                Dim clamped = Math.Clamp(value, _selectedParameterKey.Definition.Min, _selectedParameterKey.Definition.Max)
                If Math.Abs(clamped - ActiveParameterSet.GetBase(_selectedParameterKey.Key)) < 0.000000001 Then Return
                PushUndo()
                ActiveParameterSet.SetBase(_selectedParameterKey.Key, clamped)
                OnPropertyChanged()
                OnPropertyChanged(NameOf(BaseValueText))
                _rollRevision += 1
                OnPropertyChanged(NameOf(RollRevision))
            End Set
        End Property

        Public ReadOnly Property BaseValueText As String
            Get
                Return BaseValue.ToString("0.###")
            End Get
        End Property

        ' ------------------------------------------------------------------
        ' Library / dictionary / logs
        ' ------------------------------------------------------------------
        Public Property SelectedLibraryItem As LibraryEntry
            Get
                Return _selectedLibraryItem
            End Get
            Set(value As LibraryEntry)
                SetProperty(_selectedLibraryItem, value)
            End Set
        End Property

        Public Property SelectedDictionaryEntry As DictionaryEntryRow
            Get
                Return _selectedDictionaryEntry
            End Get
            Set(value As DictionaryEntryRow)
                If SetProperty(_selectedDictionaryEntry, value) Then
                    TryCast(InsertDictionaryEntryCommand, RelayCommand)?.RaiseCanExecuteChanged()
                End If
            End Set
        End Property

        Public Property DictionaryStartBeat As Double
            Get
                Return _dictionaryStartBeat
            End Get
            Set(value As Double)
                SetProperty(_dictionaryStartBeat, value)
            End Set
        End Property

        Public Property DictionaryBeats As Double
            Get
                Return _dictionaryBeats
            End Get
            Set(value As Double)
                SetProperty(_dictionaryBeats, value)
            End Set
        End Property

        Public Property DictionaryDstPitch As String
            Get
                Return _dictionaryDstPitch
            End Get
            Set(value As String)
                SetProperty(_dictionaryDstPitch, value)
            End Set
        End Property

        Public ReadOnly Property DictionaryName As String
            Get
                Return LanguageService.Translate(If(_dictionary?.Name, "内置字典"))
            End Get
        End Property

        Public ReadOnly Property DictionaryPathText As String
            Get
                Return If(_dictionaryPath, LanguageService.Translate("（内置）"))
            End Get
        End Property

        Public ReadOnly Property LibraryRoot As String
            Get
                Return If(_selectedSinger?.Model.LibraryRoot, _services.Options.LibraryRoot)
            End Get
        End Property

        Public ReadOnly Property LibraryIcon As ImageSource
            Get
                Return _libraryIcon
            End Get
        End Property

        Public ReadOnly Property HasLibraryIcon As Boolean
            Get
                Return _libraryIcon IsNot Nothing
            End Get
        End Property

        Public ReadOnly Property AvailableLanguages As ObservableCollection(Of LanguageRow)
            Get
                Return Languages
            End Get
        End Property

        Public Property SelectedLanguage As LanguageRow
            Get
                Return _selectedLanguage
            End Get
            Set(value As LanguageRow)
                If Not _languageReady OrElse value Is Nothing Then Return
                If Not SetProperty(_selectedLanguage, value) Then Return
                LanguageService.[Select](value.Pack.Code)
                RefreshLanguageText()
                Dim win = Application.Current?.MainWindow
                If win IsNot Nothing Then LanguageService.Apply(win)
            End Set
        End Property

        Public Sub BeginLanguageSelection()
            Dim row = If(Languages.FirstOrDefault(Function(r) r.Pack.Code = LanguageService.Current.Code), Languages.FirstOrDefault())
            _selectedLanguage = row
            OnPropertyChanged(NameOf(SelectedLanguage))
            RefreshLanguageText()
            _languageReady = True
        End Sub

        ' ------------------------------------------------------------------
        ' Project load / save
        ' ------------------------------------------------------------------
        Private Sub NewProject()
            LoadProject(ProjectFactory.CreateEmpty(_services.Options.LibraryRoot), Nothing)
            AddLog("info", "新建空对象工程。")
        End Sub

        Private Sub OpenProject()
            Dim dialog = New OpenFileDialog With {
                .Title = "打开工程",
                .Filter = LanguageService.TranslateFormat(
                    "VocalB1 工程 (*{0};*{1})|*{0};*{1}|JSON (*.json)|*.json|所有文件 (*.*)|*.*",
                    ProjectJson.FileExtension, ProjectJson.LegacyFileExtension)
            }
            If dialog.ShowDialog() <> True Then Return

            Try
                Dim project = ProjectJson.Load(dialog.FileName, Path.GetDirectoryName(dialog.FileName))
                LoadProject(project, dialog.FileName)
                AddLog(If(project.IsLegacyReadOnly, "warn", "info"),
                    If(project.IsLegacyReadOnly,
                        "旧版 v2 工程已加载为只读：可查看和渲染，不能编辑或保存。",
                        LanguageService.TranslateFormat("工程已打开：{0}", dialog.FileName)))
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub SaveProject()
            If Not CanEdit Then
                MessageBox.Show(LanguageService.Translate("旧版 v2 工程为只读，不能保存。请新建工程。"),
                    LanguageService.Translate("只读工程"), MessageBoxButton.OK, MessageBoxImage.Warning)
                Return
            End If

            Dim pathVal = _projectPath
            If String.IsNullOrWhiteSpace(pathVal) OrElse Not pathVal.EndsWith(ProjectJson.FileExtension, StringComparison.OrdinalIgnoreCase) Then
                Dim dialog = New SaveFileDialog With {
                    .Title = "保存工程",
                    .Filter = LanguageService.TranslateFormat("VocalB1 工程 (*{0})|*{0}", ProjectJson.FileExtension),
                    .FileName = _project.Name & ProjectJson.FileExtension
                }
                If Not String.IsNullOrWhiteSpace(pathVal) Then
                    Dim dir = Path.GetDirectoryName(pathVal)
                    If Not String.IsNullOrEmpty(dir) Then dialog.InitialDirectory = dir
                End If
                If dialog.ShowDialog() <> True Then Return
                pathVal = dialog.FileName
            End If

            Try
                ProjectJson.Save(_project, pathVal, Path.GetDirectoryName(pathVal))
                _projectPath = pathVal
                _savedSnapshot = ProjectJson.Serialize(_project, Path.GetDirectoryName(pathVal))
                ClearAutoSaveSnapshot()
                OnPropertyChanged(NameOf(ProjectPathText))
                SetStatus("已保存：{0}", Path.GetFileName(pathVal))
                AddLog("info", LanguageService.TranslateFormat("工程已保存：{0}", pathVal))
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Public Function ConfirmDiscardChanges(action As String) As Boolean
            If Not CanEdit OrElse String.IsNullOrWhiteSpace(_projectPath) Then Return True
            Dim current = ProjectJson.Serialize(_project, Path.GetDirectoryName(_projectPath))
            If String.Equals(current, _savedSnapshot, StringComparison.Ordinal) Then Return True

            Return MessageBox.Show(
                LanguageService.TranslateFormat("工程有未保存的修改，仍要{0}吗？", LanguageService.Translate(action)),
                LanguageService.Translate("未保存的修改"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) = MessageBoxResult.Yes
        End Function

        Public Sub OpenProjectFromPath(pathVal As String)
            Try
                Dim project = ProjectJson.Load(pathVal, Path.GetDirectoryName(pathVal))
                LoadProject(project, pathVal)
                AddLog(If(project.IsLegacyReadOnly, "warn", "info"),
                    If(project.IsLegacyReadOnly, "旧版工程已加载为只读。", LanguageService.TranslateFormat("工程已打开：{0}", pathVal)))
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub LoadDemo()
            Dim demo = ProjectFactory.CreateDemo(_services.Options.LibraryRoot)
            If demo.Lyrics.Count = 0 OrElse demo.Lyrics(0).Segments.Count = 0 Then
                AddLog("warn", "示例音频缺失，无法加载示例工程。")
                StatusText = "示例音频缺失"
                Return
            End If
            LoadProject(demo, Nothing)
            AddLog("info", "示例工程已加载。")
        End Sub

        Private Sub LoadProject(project As ProjectDocument, pathVal As String)
            _project = project
            _projectPath = pathVal
            _undoStack.Clear()
            _redoStack.Clear()
            _lastMixPath = Nothing
            _bgmMixPath = Nothing
            _bgmMixKey = Nothing
            _selectedLyric = Nothing
            _selectedParameterSet = Nothing
            _selectedSinger = Nothing
            _selectedSegment = Nothing
            _selectedUnit = Nothing
            _selectedParameterKey = Nothing
            _selectedNode = Nothing
            _selectedNodeRow = Nothing
            _editSingerGraph = False
            _savedSnapshot = If(pathVal Is Nothing, String.Empty, ProjectJson.Serialize(project, Path.GetDirectoryName(pathVal)))

            RebuildRows()
            RefreshLibrary()
            OnPropertyChanged(NameOf(Bpm))
            OnPropertyChanged(NameOf(BeatsPerBar))
            OnPropertyChanged(NameOf(BeatUnit))
            OnPropertyChanged(NameOf(IsLegacyReadOnly))
            OnPropertyChanged(NameOf(CanEdit))
            OnPropertyChanged(NameOf(ProjectPathText))
            OnPropertyChanged(NameOf(HasBgm))
            OnPropertyChanged(NameOf(BgmName))
            OnPropertyChanged(NameOf(BgmDurationBeats))
            OnPropertyChanged(NameOf(EditSingerGraph))
            OnPropertyChanged(NameOf(GraphOwnerText))
            OnPropertyChanged(NameOf(ActiveGraph))
            SyncVocalBusToEngine()
            OnPropertyChanged(NameOf(VocalBusEnabled))
            OnPropertyChanged(NameOf(VocalBusDeEsser))
            OnPropertyChanged(NameOf(VocalBusCompressor))
            OnPropertyChanged(NameOf(VocalBusReverbWet))
            RefreshBackgroundWaveform()
            RaiseAllCommandStates()

            ' Surface missing-plugin warnings (keep data/links intact)
            Dim pluginIssues = ProjectValidator.Validate(_project, checkAudioFiles:=False, isPluginAvailable:=AddressOf _services.Plugins.IsPluginActive)
            For Each issue In pluginIssues
                If issue.Severity = ProjectIssueSeverity.Warning AndAlso issue.Message.Contains("插件", StringComparison.Ordinal) Then
                    AddLog("warn", issue.Message)
                End If
            Next

            _pluginHostContext.RaiseProjectChanged()
            StatusText = If(_project.IsLegacyReadOnly, "旧版工程（只读）：可渲染，不可编辑或保存", "就绪")
        End Sub

        Private Sub RebuildRows()
            Dim lyricId = _selectedLyric?.Id
            Dim parameterId = _selectedParameterSet?.Id
            Dim singerId = _selectedSinger?.Id
            Dim instId = _selectedInstrumentTrack?.Id
            Dim masterEffId = _selectedMasterEffect?.Model.Id

            Lyrics.Clear()
            For Each l In _project.Lyrics
                Lyrics.Add(New LyricRow(l))
            Next

            ParameterSets.Clear()
            For Each p In _project.ParameterSets
                ParameterSets.Add(New ParameterSetRow(p))
            Next

            Singers.Clear()
            For Each s In _project.Singers
                Singers.Add(New SingerRow(s, AddressOf ResolveLyricName, AddressOf ResolveParameterName, AddressOf RefreshAllDetails))
            Next

            InstrumentTracks.Clear()
            For Each t In _project.InstrumentTracks
                InstrumentTracks.Add(New InstrumentTrackRow(t, _services.Plugins.FindInstrumentPlugin(t.PluginId) IsNot Nothing))
            Next

            MasterEffects.Clear()
            For Each eff In _project.MasterEffects
                MasterEffects.Add(New EffectSlotRow(eff, _services.Plugins.FindEffectPlugin(eff.PluginId) IsNot Nothing))
            Next

            _selectedSinger = If(Singers.FirstOrDefault(Function(r) r.Id = singerId), Singers.FirstOrDefault())
            _selectedLyric = If(Lyrics.FirstOrDefault(Function(r) r.Id = lyricId),
                If(Lyrics.FirstOrDefault(Function(r) r.Id = _selectedSinger?.Model.LyricId), Lyrics.FirstOrDefault()))
            _selectedParameterSet = If(ParameterSets.FirstOrDefault(Function(r) r.Id = parameterId),
                If(ParameterSets.FirstOrDefault(Function(r) r.Id = _selectedSinger?.Model.ParameterSetId), ParameterSets.FirstOrDefault()))
            _selectedInstrumentTrack = If(InstrumentTracks.FirstOrDefault(Function(r) r.Id = instId), InstrumentTracks.FirstOrDefault())
            _selectedMasterEffect = If(MasterEffects.FirstOrDefault(Function(r) r.Model.Id = masterEffId), MasterEffects.FirstOrDefault())

            OnPropertyChanged(NameOf(SelectedSinger))
            OnPropertyChanged(NameOf(SelectedLyric))
            OnPropertyChanged(NameOf(SelectedParameterSet))
            OnPropertyChanged(NameOf(ActiveLyric))
            OnPropertyChanged(NameOf(ActiveParameterSet))
            OnPropertyChanged(NameOf(SelectedSingerLyric))
            OnPropertyChanged(NameOf(SelectedSingerParameter))
            OnPropertyChanged(NameOf(SelectedSingerVoicebank))
            OnPropertyChanged(NameOf(GraphOwnerText))
            OnPropertyChanged(NameOf(ActiveGraph))
            OnPropertyChanged(NameOf(LibraryRoot))
            OnPropertyChanged(NameOf(SelectedInstrumentTrack))
            OnPropertyChanged(NameOf(SelectedMasterEffect))

            RefreshParameterKeys()
            RefreshSegments()
            RefreshLyricUnits()
            ResetNodeSelection()
            SyncLyricInput()
            RefreshActiveInstrumentEditor()
            RefreshActiveEffectEditor()
            TryCast(RemoveInstrumentTrackCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(AddInstrumentDemoNotesCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(RemoveMasterEffectCommand, RelayCommand)?.RaiseCanExecuteChanged()
        End Sub

        Private Sub SyncLyricInput()
            Dim txt = If(ActiveLyric?.Phrase.Text, String.Empty)
            If Not String.Equals(_lyricInput, txt, StringComparison.Ordinal) Then
                LyricInput = txt
            End If
        End Sub

        Private Function ResolveLyricName(id As String) As String
            Return _project.FindLyric(id)?.Name
        End Function

        Private Function ResolveParameterName(id As String) As String
            Return _project.FindParameterSet(id)?.Name
        End Function

        Private Sub ReportVoicebankIssues(lyric As LyricDocument, singer As SingerDocument)
            For Each issue In ProjectValidator.ValidateVoicebank(lyric, singer)
                AddLog(If(issue.Severity = ProjectIssueSeverity.Error, "error", "warn"), issue.Message)
            Next
        End Sub

        Private Async Function AnalyzeVoicebankThenReportAsync(singer As SingerDocument, lyric As LyricDocument) As Task
            Await EnsureVoicebankAnalysisAsync(singer).ConfigureAwait(True)
            ReportVoicebankIssues(lyric, singer)
        End Function

        Private Async Function EnsureVoicebankAnalysisAsync(singer As SingerDocument, Optional cancellationToken As CancellationToken = Nothing, Optional force As Boolean = False) As Task(Of Boolean)
            Dim root = singer.LibraryRoot
            If String.IsNullOrWhiteSpace(root) OrElse Not Directory.Exists(root) Then Return False
            If Not force AndAlso VoicebankAnalysisCache.TryGet(root, Nothing) Then Return True

            Dim key = VoicebankAnalysisCache.NormalizeRoot(root)
            Dim t As Task(Of Boolean) = Nothing
            SyncLock _analysisSync
                If Not _analysisTasks.TryGetValue(key, t) Then
                    t = RunVoicebankAnalysisAsync(root, cancellationToken)
                    _analysisTasks(key) = t
                End If
            End SyncLock

            Dim measured = Await t.ConfigureAwait(True)
            SyncLock _analysisSync
                Dim currentTask As Task(Of Boolean) = Nothing
                If _analysisTasks.TryGetValue(key, currentTask) AndAlso ReferenceEquals(currentTask, t) Then
                    _analysisTasks.Remove(key)
                End If
            End SyncLock
            Return measured
        End Function

        Private Async Function RunVoicebankAnalysisAsync(root As String, cancellationToken As CancellationToken) As Task(Of Boolean)
            Dim name = Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            AddLog("info", LanguageService.TranslateFormat("开始分解声库「{0}」…", name))
            BeginAnalysisUi(name)

            Dim progress = New Progress(Of EngineEvent)(Sub(e)
                                                            Select Case e.Kind
                                                                Case EngineEventKind.Progress
                                                                    AnalysisProgress = If(e.Progress, 0.0)
                                                                    AnalysisCurrentSample = e.Message
                                                                    SetStatus("正在分解声库「{0}」{1:0}% {2}", name, If(e.Progress, 0.0) * 100, e.Message)
                                                                Case EngineEventKind.Warning
                                                                    AddLog("warn", e.Message)
                                                                Case EngineEventKind.Log
                                                                    AddLog("info", e.Message)
                                                            End Select
                                                        End Sub)

            Try
                If Not _services.Engine.IsReady Then
                    Await _services.Engine.InitializeAsync(cancellationToken).ConfigureAwait(True)
                End If

                Dim analysis = Await _services.Engine.AnalyzeVoicebankAsync(root, progress, cancellationToken).ConfigureAwait(True)
                VoicebankAnalysisCache.Set(root, analysis)

                AddLog("info", LanguageService.TranslateFormat("声库分解完成：{0} 个音节，{1} 个样本失败。", analysis.Phonemes.Count, analysis.Failed.Count))
                For Each failed In analysis.Failed.Take(20)
                    AddLog("warn", LanguageService.TranslateFormat("样本分解失败：{0}", failed))
                Next

                RefreshFormantInfo()
                SetStatus("声库「{0}」分解完成", name)
                Return True
            Catch ex As OperationCanceledException
                AddLog("warn", LanguageService.TranslateFormat("声库「{0}」分解已取消。", name))
                Return False
            Catch ex As Exception
                AddLog("error", LanguageService.TranslateFormat("声库「{0}」分解失败：{1}", name, ex.Message))
                Return False
            Finally
                EndAnalysisUi()
            End Try
        End Function

        Private Sub BeginAnalysisUi(bankName As String)
            Interlocked.Increment(_analysisRunning)
            AnalysisBankName = bankName
            AnalysisProgress = 0
            AnalysisCurrentSample = String.Empty
            IsAnalyzingVoicebank = True
        End Sub

        Private Sub EndAnalysisUi()
            If Interlocked.Decrement(_analysisRunning) > 0 Then Return
            Interlocked.Exchange(_analysisRunning, 0)
            IsAnalyzingVoicebank = False
        End Sub

        Private Sub RefreshFormantInfo()
            OnPropertyChanged(NameOf(UnitFormantInfo))
            OnPropertyChanged(NameOf(UnitFormantValues))
            OnPropertyChanged(NameOf(UnitFormantHint))
        End Sub

        Private Sub RefreshAllDetails()
            For Each row In Lyrics : row.Refresh() : Next
            For Each row In ParameterSets : row.Refresh() : Next
            For Each row In Singers : row.Refresh() : Next
            For Each row In InstrumentTracks : row.Refresh() : Next
        End Sub

        ' ------------------------------------------------------------------
        ' Undo / redo
        ' ------------------------------------------------------------------
        Private Sub PushUndo(Optional actionLabel As String = "编辑操作")
            If Not CanEdit Then Return
            _undoStack.Add(_project.Clone())
            _undoDescriptions.Add($"{DateTime.Now:HH:mm:ss} · {actionLabel}")
            If _undoStack.Count > MaxUndoSteps Then
                _undoStack.RemoveAt(0)
                If _undoDescriptions.Count > 0 Then _undoDescriptions.RemoveAt(0)
            End If
            _redoStack.Clear()
            TryCast(UndoCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(RedoCommand, RelayCommand)?.RaiseCanExecuteChanged()
        End Sub

        Private Sub Undo()
            If _undoStack.Count = 0 Then Return
            _redoStack.Add(_project.Clone())
            _project = _undoStack(_undoStack.Count - 1)
            _undoStack.RemoveAt(_undoStack.Count - 1)
            If _undoDescriptions.Count > 0 Then _undoDescriptions.RemoveAt(_undoDescriptions.Count - 1)
            RebuildRows()
            RefreshLibrary()
            RaiseAllCommandStates()
            AddLog("info", "撤销。")
            _pluginHostContext.RaiseProjectChanged()
        End Sub

        Private Sub Redo()
            If _redoStack.Count = 0 Then Return
            _undoStack.Add(_project.Clone())
            _project = _redoStack(_redoStack.Count - 1)
            _redoStack.RemoveAt(_redoStack.Count - 1)
            RebuildRows()
            RefreshLibrary()
            RaiseAllCommandStates()
            AddLog("info", "重做。")
            _pluginHostContext.RaiseProjectChanged()
        End Sub

        ' ------------------------------------------------------------------
        ' Lyric data-block commands
        ' ------------------------------------------------------------------
        Private Sub AddLyric()
            PushUndo()
            Dim lyric = ProjectFactory.CreateLyric(ProjectDocument.UniqueName("歌词", _project.Lyrics.Select(Function(l) l.Name)))
            _project.Lyrics.Add(lyric)
            RebuildRows()
            SelectedLyric = Lyrics.FirstOrDefault(Function(r) r.Id = lyric.Id)
            AddLogFormat("info", "新建歌词「{0}」（孤立数据块，需绑定到歌手）。", lyric.Name)
            _pluginHostContext.RaiseProjectChanged()
        End Sub

        Private Sub RemoveLyric()
            Dim row = SelectedLyric
            If row Is Nothing Then Return
            Dim users = _project.LyricUsers(row.Id)
            If users > 0 Then
                MessageBox.Show(LanguageService.TranslateFormat("歌词「{0}」仍被 {1} 个歌手引用。请先解除绑定。", row.Name, users),
                    LanguageService.Translate("无法删除"), MessageBoxButton.OK, MessageBoxImage.Warning)
                Return
            End If
            PushUndo()
            _project.Lyrics.Remove(row.Model)
            RebuildRows()
            AddLogFormat("info", "删除歌词「{0}」。", row.Name)
            _pluginHostContext.RaiseProjectChanged()
        End Sub

        Private Sub DuplicateLyric()
            Dim row = SelectedLyric
            If row Is Nothing Then Return
            PushUndo()
            Dim copy = row.Model.Clone()
            copy.Id = Guid.NewGuid().ToString("N")
            copy.Name = ProjectDocument.UniqueName(row.Name & " 副本", _project.Lyrics.Select(Function(l) l.Name))
            _project.Lyrics.Add(copy)
            RebuildRows()
            SelectedLyric = Lyrics.FirstOrDefault(Function(r) r.Id = copy.Id)
        End Sub

        Private Sub ToggleLyricFake()
            Dim row = SelectedLyric
            If row Is Nothing Then Return
            PushUndo()
            row.Model.FakeUser = Not row.Model.FakeUser
            row.Refresh()
            AddLogFormat("info", "歌词「{0}」伪用户 = {1}。", row.Name, row.Model.FakeUser)
        End Sub

        Private Sub CommitLyric()
            Dim lyric = ActiveLyric
            If lyric Is Nothing OrElse _dictionary Is Nothing Then Return

            If String.IsNullOrWhiteSpace(LyricInput) Then
                If lyric.Phrase.Words.Count > 0 Then
                    AddLog("warn", LanguageService.Translate("歌词为空，未修改音轨。"))
                    SetLyricStatus("歌词为空，未修改音轨。")
                End If
                Return
            End If
            If String.Equals(LyricInput, lyric.Phrase.Text, StringComparison.Ordinal) Then Return

            Try
                Dim result = LyricPhraseParser.Parse(
                    _dictionary,
                    LyricInput,
                    If(String.IsNullOrWhiteSpace(_dictionaryPath), Nothing, Path.GetDirectoryName(_dictionaryPath)),
                    ResolveDictionaryLibraryRoot())

                PushUndo()
                Dim transition = Math.Round(0.25 * FramesPerBeatConstant / Math.Max(1.0, _project.Bpm))
                Dim applied = LyricPhraseComposer.Apply(lyric.Phrase, result.Words, lyric, DefaultLyricUnitBeats, transition, LyricBlockPitch)
                If String.IsNullOrWhiteSpace(lyric.Name) OrElse lyric.Name.StartsWith("歌词", StringComparison.Ordinal) Then
                    lyric.Name = LyricInput.Trim()
                End If

                For Each missing In result.MissingAudio
                    AddLog("warn", "缺少音频：" & missing)
                Next
                For Each unmatched In result.Unmatched
                    AddLog("warn", "字典未收录：" & unmatched)
                Next

                If result.MissingAudio.Count > 0 Then
                    SetLyricStatus("已应用：复用 {0}，新增 {1}，移除 {2}，缺音频 {3}", applied.Reused, applied.Added, applied.Removed, result.MissingAudio.Count)
                Else
                    SetLyricStatus("已应用：复用 {0}，新增 {1}，移除 {2}", applied.Reused, applied.Added, applied.Removed)
                End If
                AddLog("info", LyricStatus)
                _rollRevision += 1
                OnPropertyChanged(NameOf(RollRevision))
                RebuildRows()
                _pluginHostContext.RaiseProjectChanged()
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub CreateSegmentAt(beatStart As Double, beatEnd As Double, semitone As Integer)
            Dim lyric = ActiveLyric
            If lyric Is Nothing OrElse Not CanEdit Then Return

            Dim entry = If(SelectedLibraryItem, Library.FirstOrDefault())
            Dim pathVal = entry?.Path
            If pathVal Is Nothing Then
                Dim dialog = New OpenFileDialog With {
                    .Title = "为新音符选择音频",
                    .Filter = LanguageService.Translate("WAV 音频 (*.wav)|*.wav|所有文件 (*.*)|*.*")
                }
                If dialog.ShowDialog() <> True Then Return
                pathVal = dialog.FileName
            End If

            PushUndo()
            Dim length = Math.Max(0.25, beatEnd - beatStart)
            Dim start = SegmentLayout.FindFreeStart(lyric, beatStart, length)
            Dim segment = New VoiceSegment With {
                .Audio = pathVal,
                .SrcPitch = VoiceSegment.DefaultSrcPitch,
                .DstPitch = PitchMath.ToPitchName(semitone),
                .BeatStart = start,
                .BeatEnd = start + length,
                .Transition = If(lyric.Segments.Count > 0, Math.Round(0.25 * FramesPerBeatConstant / Math.Max(1.0, _project.Bpm)), 0.0),
                .Phoneme = If(entry?.DisplayName, Path.GetFileNameWithoutExtension(pathVal))
            }
            lyric.Segments.Add(segment)
            lyric.Segments.Sort(Function(a, b) a.BeatStart.CompareTo(b.BeatStart))
            lyric.AddPitchAnchor(segment)
            LyricPhraseComposer.SyncWithSegments(lyric.Phrase, lyric)

            _rollRevision += 1
            OnPropertyChanged(NameOf(RollRevision))
            RefreshSegments()
            RefreshLyricUnits()
            AddLogFormat("info", "新增发音段：{0}，{1:0.##} → {2:0.##} 拍。", segment.Phoneme, segment.BeatStart, segment.BeatEnd)
            _pluginHostContext.RaiseProjectChanged()
        End Sub

        Private Sub DeleteSelection()
            If Not CanEdit Then Return

            If _selectedSegment IsNot Nothing AndAlso ActiveLyric IsNot Nothing Then
                Dim segModel = _selectedSegment.Model
                Dim lyric = ActiveLyric
                PushUndo()
                lyric.PitchRaster?.ClearRange(segModel.BeatStart, segModel.BeatEnd)
                lyric.Segments.Remove(segModel)
                lyric.PitchLine.RemoveAll(Function(p) p.SegmentId = segModel.Id)
                For Each word In lyric.Phrase.Words
                    For Each unit In word.Units.Where(Function(u) u.SegmentId = segModel.Id)
                        unit.IsRest = True
                        unit.SegmentId = Nothing
                        unit.Audio = String.Empty
                        unit.Display = "休止"
                    Next
                Next
                _rollRevision += 1
                OnPropertyChanged(NameOf(RollRevision))
                RefreshSegments()
                RefreshLyricUnits()
                _pluginHostContext.RaiseProjectChanged()
                Return
            End If

            If _selectedUnit IsNot Nothing Then
                PushUndo()
                _selectedUnit.Model.IsRest = True
                _selectedUnit.Model.SegmentId = Nothing
                _selectedUnit.Model.Audio = String.Empty
                _selectedUnit.Model.Display = "休止"
                RefreshLyricUnits()
                _pluginHostContext.RaiseProjectChanged()
            End If
        End Sub

        Private Sub RefreshSegments()
            _syncingRows = True
            Dim selectedId = _selectedSegment?.Model.Id
            Segments.Clear()
            Dim lyric = ActiveLyric
            If lyric IsNot Nothing Then
                For i As Integer = 0 To lyric.Segments.Count - 1
                    Segments.Add(New SegmentRow(lyric.Segments(i), i))
                Next
            End If
            _selectedSegment = If(Segments.FirstOrDefault(Function(r) r.Model.Id = selectedId), Segments.FirstOrDefault())
            _syncingRows = False
            OnPropertyChanged(NameOf(SelectedSegment))
            OnPropertyChanged(NameOf(HasSelectedSegment))
            If _selectedSegment IsNot Nothing Then
                _selectedNoteIndex = Segments.IndexOf(_selectedSegment)
                OnPropertyChanged(NameOf(SelectedNoteIndex))
            End If
        End Sub

        Private Sub RefreshLyricUnits()
            _syncingRows = True
            Dim selectedId = _selectedUnit?.Id
            LyricUnits.Clear()
            Dim lyric = ActiveLyric
            If lyric IsNot Nothing Then
                For Each unit In lyric.Phrase.Words.SelectMany(Function(w) w.Units)
                    LyricUnits.Add(New LyricUnitRow(unit))
                Next
            End If
            _selectedUnit = If(LyricUnits.FirstOrDefault(Function(r) r.Id = selectedId), LyricUnits.FirstOrDefault())
            _syncingRows = False
            OnPropertyChanged(NameOf(SelectedUnit))
            _unitFormantText = If(_selectedUnit IsNot Nothing AndAlso _selectedUnit.Model.FormantHz IsNot Nothing AndAlso _selectedUnit.Model.FormantHz.Length = 7,
                String.Join(", ", _selectedUnit.Model.FormantHz.Select(Function(v) v.ToString("0"))),
                String.Empty)
            OnPropertyChanged(NameOf(UnitVowel))
            OnPropertyChanged(NameOf(UnitFormantText))
            OnPropertyChanged(NameOf(UnitFormantInfo))
            OnPropertyChanged(NameOf(UnitFormantValues))
            OnPropertyChanged(NameOf(UnitFormantHint))
            OnPropertyChanged(NameOf(UnitUsesAbsoluteAudio))
        End Sub

        Private Sub ApplyUnitFormants()
            If _selectedUnit Is Nothing Then Return
            Dim parts = UnitFormantText.Split(New Char() {","c, " "c, ";"c}, StringSplitOptions.RemoveEmptyEntries)
            If parts.Length <> 7 Then
                ReportError(New StageException(NameOf(MainViewModel), "apply-formants",
                    LanguageService.TranslateFormat("需要 7 个共振峰目标，实际 {0} 个。", parts.Length)))
                Return
            End If

            Dim values = New Double(6) {}
            For i As Integer = 0 To 6
                Dim v As Double
                If Not Double.TryParse(parts(i), v) OrElse Not Double.IsFinite(v) OrElse v <= 0 Then
                    ReportError(New StageException(NameOf(MainViewModel), "apply-formants",
                        LanguageService.TranslateFormat("F{0} 不是有效正数：{1}", i + 1, parts(i))))
                    Return
                End If
                If i > 0 AndAlso v <= values(i - 1) Then
                    ReportError(New StageException(NameOf(MainViewModel), "apply-formants",
                        LanguageService.TranslateFormat("F{0} 必须大于 F{1}。", i + 1, i)))
                    Return
                End If
                values(i) = v
            Next

            PushUndo()
            _selectedUnit.Model.FormantHz = values
            Dim segment = ActiveLyric?.Segments.FirstOrDefault(Function(s) s.Id = _selectedUnit.Model.SegmentId)
            If segment IsNot Nothing Then segment.FormantHz = values.ToArray()
            _selectedUnit.Refresh()
            RefreshSegments()
            OnPropertyChanged(NameOf(UnitFormantInfo))
            OnPropertyChanged(NameOf(UnitFormantValues))
            OnPropertyChanged(NameOf(UnitFormantHint))
            AddLogFormat("info", "音节「{0}」共振峰目标已设置。", _selectedUnit.Display)
        End Sub

        Private Sub ClearUnitFormants()
            If _selectedUnit Is Nothing Then Return
            PushUndo()
            _selectedUnit.Model.FormantHz = Nothing
            Dim segment = ActiveLyric?.Segments.FirstOrDefault(Function(s) s.Id = _selectedUnit.Model.SegmentId)
            If segment IsNot Nothing Then segment.FormantHz = Nothing
            UnitFormantText = String.Empty
            _selectedUnit.Refresh()
            RefreshSegments()
            OnPropertyChanged(NameOf(UnitFormantInfo))
            OnPropertyChanged(NameOf(UnitFormantValues))
            OnPropertyChanged(NameOf(UnitFormantHint))
            AddLog("info", "已恢复为元音管理器自动控制。")
        End Sub

        ' ------------------------------------------------------------------
        ' Parameter data-block commands
        ' ------------------------------------------------------------------
        Private Sub AddParameterSet()
            PushUndo()
            Dim parameters = ProjectFactory.CreateParameterSet(ProjectDocument.UniqueName("参数", _project.ParameterSets.Select(Function(p) p.Name)))
            _project.ParameterSets.Add(parameters)
            RebuildRows()
            SelectedParameterSet = ParameterSets.FirstOrDefault(Function(r) r.Id = parameters.Id)
            AddLogFormat("info", "新建参数「{0}」。", parameters.Name)
        End Sub

        Private Sub RemoveParameterSet()
            Dim row = SelectedParameterSet
            If row Is Nothing Then Return
            Dim users = _project.ParameterSetUsers(row.Id)
            If users > 0 Then
                MessageBox.Show(LanguageService.TranslateFormat("参数「{0}」仍被 {1} 个歌手引用。请先解除绑定。", row.Name, users),
                    LanguageService.Translate("无法删除"), MessageBoxButton.OK, MessageBoxImage.Warning)
                Return
            End If
            PushUndo()
            _project.ParameterSets.Remove(row.Model)
            RebuildRows()
        End Sub

        Private Sub DuplicateParameterSet()
            Dim row = SelectedParameterSet
            If row Is Nothing Then Return
            PushUndo()
            Dim copy = row.Model.Clone()
            copy.Id = Guid.NewGuid().ToString("N")
            copy.Name = ProjectDocument.UniqueName(row.Name & " 副本", _project.ParameterSets.Select(Function(p) p.Name))
            _project.ParameterSets.Add(copy)
            RebuildRows()
            SelectedParameterSet = ParameterSets.FirstOrDefault(Function(r) r.Id = copy.Id)
        End Sub

        Private Sub ToggleParameterFake()
            Dim row = SelectedParameterSet
            If row Is Nothing Then Return
            PushUndo()
            row.Model.FakeUser = Not row.Model.FakeUser
            row.Refresh()
        End Sub

        Private Sub RefreshParameterKeys()
            _syncingRows = True
            Dim selectedKey = _selectedParameterKey?.Key
            ParameterKeyRows.Clear()
            Dim outputs = If(ActiveGraph IsNot Nothing, ActiveGraph.WrittenKeys(), New List(Of String)())
            Dim definitions = ParameterKeys.All _
                .OrderBy(Function(d) If(d.IsFormant, 0, 1)) _
                .ThenBy(Function(d) If(d.Key.StartsWith("formant.F", StringComparison.Ordinal), 0, 1)) _
                .ThenBy(Function(d) d.Key)
            For Each definition In definitions
                Dim row = New ParameterKeyRow(definition)
                row.Refresh(outputs.Contains(definition.Key, StringComparer.Ordinal))
                ParameterKeyRows.Add(row)
            Next
            _selectedParameterKey = If(ParameterKeyRows.FirstOrDefault(Function(k) k.Key = selectedKey), ParameterKeyRows.FirstOrDefault())
            _syncingRows = False
            OnPropertyChanged(NameOf(SelectedParameterKey))
            OnPropertyChanged(NameOf(BaseValue))
            OnPropertyChanged(NameOf(IsBaseEditable))
        End Sub

        Private Sub SelectOutputNodeFor(key As ParameterKeyRow)
            Dim graph = ActiveGraph
            If key Is Nothing OrElse graph Is Nothing Then Return
            Dim node = If(graph.GroupFor(key.Key), graph.OutputNode())
            If node IsNot Nothing AndAlso Not ReferenceEquals(node, _selectedNode) Then
                SelectedNode = node
            End If
        End Sub

        Private Sub ResetNodeSelection()
            _syncingRows = True
            _selectedNode = Nothing
            _selectedNodeRow = Nothing
            _syncingRows = False
            OnPropertyChanged(NameOf(SelectedNode))
            OnPropertyChanged(NameOf(SelectedNodeRow))
            TryCast(RemoveNodeCommand, RelayCommand)?.RaiseCanExecuteChanged()
            BumpGraph()
            FrameGraph()
        End Sub

        Private Sub BumpGraph()
            _graphRevision += 1
            OnPropertyChanged(NameOf(GraphRevision))
        End Sub

        Private Sub OnNodeChanged()
            _rollRevision += 1
            OnPropertyChanged(NameOf(RollRevision))
            BumpGraph()
            RefreshParameterKeys()
        End Sub

        Private Sub AddOutputNode()
            Dim graph = ActiveGraph
            Dim key = _selectedParameterKey
            If graph Is Nothing OrElse key Is Nothing Then Return

            Dim socket = ParameterNodeGraph.SocketOfKey(key.Key)
            If socket < 0 Then
                AddLogFormat("warn", "「{0}」不属于共振峰/气声汇总，继续使用基础值。", key.Definition.Label)
                Return
            End If

            PushUndo()
            Dim output = If(graph.OutputNode(), graph.Add(NodeKind.ParameterOutput, 690, 260))
            Dim groupKind = ParameterNodeGraph.GroupKindOfSocket(socket)
            Dim group = If(graph.Nodes.FirstOrDefault(Function(n) n.Kind = groupKind), graph.Add(groupKind, 420, 24 + socket * 230))
            graph.Connect(group.Id, 0, output.Id, socket)
            SelectedNode = group
            NotifyGraphChanged()
            AddLogFormat("info", "节点图：{0} 已接到参数输出，「{1}」生效。", NodeCatalog.Get(groupKind).Title, key.Definition.Label)
        End Sub

        Private Sub AddNode(kind As NodeKind)
            Dim graph = ActiveGraph
            If graph Is Nothing Then Return

            PushUndo()
            Dim anchor = SelectedNode
            Dim node = graph.Add(kind, If(anchor Is Nothing, 60, anchor.X + 40), If(anchor Is Nothing, 60, anchor.Y + 100))

            Select Case kind
                Case NodeKind.ParameterInput
                    node.Text = If(SuggestedOutputKey(), "breathGain")
                Case NodeKind.FieldDecompose
                    Dim data = graph.Nodes.FirstOrDefault(Function(n) n.Kind = NodeKind.VoicebankData)
                    If data IsNot Nothing Then graph.Connect(data.Id, 0, node.Id, 0)
                Case NodeKind.ParameterOutput
                    For socket As Integer = 0 To ParameterNodeGraph.BreathSocket
                        Dim groupKind = ParameterNodeGraph.GroupKindOfSocket(socket)
                        Dim group = graph.Nodes.FirstOrDefault(Function(n) n.Kind = groupKind)
                        If group IsNot Nothing Then graph.Connect(group.Id, 0, node.Id, socket)
                    Next
            End Select

            SelectedNode = node
            NotifyGraphChanged()
            AddLogFormat("info", "节点图：添加「{0}」节点。", NodeCatalog.Get(kind).Title)
        End Sub

        Private Sub AddSelectedPluginNode()
            Dim graph = ActiveGraph
            Dim choice = SelectedPluginNodeChoice
            If graph Is Nothing OrElse choice Is Nothing Then Return

            PushUndo()
            Dim anchor = SelectedNode
            Dim runtimeDef = New PluginNodeRuntimeDefinition With {
                .PluginId = choice.Item.PluginId,
                .NodeTypeId = choice.Item.Descriptor.NodeTypeId,
                .Title = choice.Item.Descriptor.Title,
                .Category = choice.Item.Descriptor.Category,
                .Color = choice.Item.Descriptor.Color,
                .Inputs = choice.Item.Descriptor.Inputs,
                .Outputs = choice.Item.Descriptor.Outputs
            }
            Dim node = graph.AddPluginNode(choice.Item.PluginId, choice.Item.Descriptor.NodeTypeId,
                If(anchor Is Nothing, 60, anchor.X + 40),
                If(anchor Is Nothing, 60, anchor.Y + 100),
                runtimeDef)
            SelectedNode = node
            NotifyGraphChanged()
            AddLogFormat("info", "节点图：添加插件节点「{0}」。", choice.Item.Descriptor.Title)
        End Sub

        Private Sub RemoveSelectedNode()
            Dim graph = ActiveGraph
            Dim node = SelectedNode
            If graph Is Nothing OrElse node Is Nothing Then Return
            PushUndo()
            graph.RemoveNode(node.Id)
            ResetNodeSelection()
            RefreshParameterKeys()
        End Sub

        Private Sub FrameGraph()
            _frameRevision += 1
            OnPropertyChanged(NameOf(FrameRevision))
        End Sub

        ' INodeGraphHost
        Public Sub PushGraphUndo() Implements INodeGraphHost.PushGraphUndo
            PushUndo()
        End Sub

        Public Sub NotifyGraphChanged() Implements INodeGraphHost.NotifyGraphChanged
            _rollRevision += 1
            OnPropertyChanged(NameOf(RollRevision))
            BumpGraph()
            RefreshParameterKeys()
            _selectedNodeRow?.Refresh()
        End Sub

        Public Function SuggestedOutputKey() As String Implements INodeGraphHost.SuggestedOutputKey
            Return _selectedParameterKey?.Key
        End Function

        Public Function GetPluginNodes() As IReadOnlyList(Of LoadedPluginNodeItem) Implements INodeGraphHost.GetPluginNodes
            Return _services.Plugins.GetNodeItems()
        End Function

        ' ------------------------------------------------------------------
        ' Singer data-block commands
        ' ------------------------------------------------------------------
        Private Sub AddSinger()
            PushUndo()
            Dim singer = ProjectFactory.AddSingerBundle(
                _project,
                ProjectDocument.UniqueName("歌手", _project.Singers.Select(Function(s) s.Name)),
                If(SelectedLibraryItem?.Path, _services.Options.LibraryRoot))
            RebuildRows()
            SelectedSinger = Singers.FirstOrDefault(Function(r) r.Id = singer.Id)
            AddLogFormat("info", "新建歌手「{0}」，已自动创建并绑定独立歌词与参数。", singer.Name)
            _pluginHostContext.RaiseProjectChanged()
        End Sub

        Private Sub RemoveSinger()
            Dim row = SelectedSinger
            If row Is Nothing Then Return
            PushUndo()
            _project.Singers.Remove(row.Model)
            Dim lyric = _project.FindLyric(row.Model.LyricId)
            If lyric IsNot Nothing AndAlso _project.LyricUsers(lyric.Id) = 0 AndAlso Not lyric.FakeUser Then
                _project.Lyrics.Remove(lyric)
            End If
            Dim parameters = _project.FindParameterSet(row.Model.ParameterSetId)
            If parameters IsNot Nothing AndAlso _project.ParameterSetUsers(parameters.Id) = 0 AndAlso Not parameters.FakeUser Then
                _project.ParameterSets.Remove(parameters)
            End If
            RebuildRows()
            AddLogFormat("info", "删除歌手「{0}」及其孤立歌词。", row.Name)
            _pluginHostContext.RaiseProjectChanged()
        End Sub

        Private Sub DuplicateSinger()
            Dim row = SelectedSinger
            If row Is Nothing Then Return
            PushUndo()
            Dim lyric = If(row.Model.LyricId IsNot Nothing, _project.FindLyric(row.Model.LyricId)?.Clone(), Nothing)
            If lyric Is Nothing Then lyric = ProjectFactory.CreateLyric("歌词")
            lyric.Id = Guid.NewGuid().ToString("N")
            lyric.Name = ProjectDocument.UniqueName(row.Name & " - 歌词", _project.Lyrics.Select(Function(l) l.Name))
            _project.Lyrics.Add(lyric)

            Dim copy = row.Model.Clone()
            copy.Id = Guid.NewGuid().ToString("N")
            copy.Name = ProjectDocument.UniqueName(row.Name & " 副本", _project.Singers.Select(Function(s) s.Name))
            copy.LyricId = lyric.Id
            _project.Singers.Add(copy)
            RebuildRows()
            SelectedSinger = Singers.FirstOrDefault(Function(r) r.Id = copy.Id)
            AddLogFormat("info", "复制歌手「{0}」：参数共享，歌词独立。", row.Name)
            _pluginHostContext.RaiseProjectChanged()
        End Sub

        Private Sub ToggleSingerFake()
            Dim row = SelectedSinger
            If row Is Nothing Then Return
            PushUndo()
            row.Model.FakeUser = Not row.Model.FakeUser
            row.Refresh()
        End Sub

        Private Sub PurgeOrphans()
            Dim orphans = _project.FindOrphanNames()
            If orphans.Count = 0 Then
                AddLog("info", "没有需要清理的孤立数据块。")
                Return
            End If
            If MessageBox.Show(LanguageService.TranslateFormat("将清理 {0} 个孤立数据块：\n{1}", orphans.Count, String.Join(vbLf, orphans)),
                LanguageService.Translate("清理孤立数据块"), MessageBoxButton.OKCancel, MessageBoxImage.Question) <> MessageBoxResult.OK Then
                Return
            End If
            PushUndo()
            Dim count = _project.PurgeOrphans()
            RebuildRows()
            AddLogFormat("info", "已清理 {0} 个孤立数据块。", count)
        End Sub

        ' ------------------------------------------------------------------
        ' Library / dictionary
        ' ------------------------------------------------------------------
        Private Sub RefreshLibrary()
            Library.Clear()
            RefreshVoicebanks()
            For Each entry In LibraryScanner.Scan(LibraryRoot)
                Library.Add(entry)
            Next
            RefreshLibraryIcon()
            OnPropertyChanged(NameOf(LibraryRoot))
            SetStatus("声库：{0} 个音频", Library.Count)
        End Sub

        Private Sub RefreshVoicebanks()
            Voicebanks.Clear()
            Dim root = Path.Combine(_services.Options.RepositoryRoot, "voicebank")
            If Directory.Exists(root) Then
                For Each dirPath In Directory.EnumerateDirectories(root).OrderBy(Function(d) d)
                    Voicebanks.Add(New VoicebankOption(Path.GetFileName(dirPath), dirPath))
                Next
            End If

            Dim current = LibraryRoot
            If Not String.IsNullOrWhiteSpace(current) AndAlso Not Voicebanks.Any(Function(v) String.Equals(v.Path, current, StringComparison.OrdinalIgnoreCase)) Then
                Voicebanks.Insert(0, New VoicebankOption(Path.GetFileName(current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), current))
            End If
        End Sub

        Private Sub RefreshLibraryIcon()
            Dim root = LibraryRoot
            Dim pathVal As String = Nothing
            If Not String.IsNullOrWhiteSpace(root) AndAlso Directory.Exists(root) Then
                pathVal = Directory.EnumerateFiles(root, "*", New EnumerationOptions With {.RecurseSubdirectories = True, .IgnoreInaccessible = True}) _
                    .Where(AddressOf IsImageFile) _
                    .OrderBy(Function(p) p.Length) _
                    .ThenBy(Function(p) p, StringComparer.OrdinalIgnoreCase) _
                    .FirstOrDefault()
            End If
            _libraryIcon = If(LoadImage(pathVal), LoadAppIcon())
            OnPropertyChanged(NameOf(LibraryIcon))
            OnPropertyChanged(NameOf(HasLibraryIcon))
        End Sub

        Private Shared ReadOnly ImageExtensions As String() = {".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff", ".ico"}

        Private Shared Function IsImageFile(pathVal As String) As Boolean
            Return ImageExtensions.Contains(Path.GetExtension(pathVal), StringComparer.OrdinalIgnoreCase)
        End Function

        Private Function LoadImage(pathVal As String) As ImageSource
            If pathVal Is Nothing Then Return Nothing
            Try
                Dim image = New BitmapImage()
                image.BeginInit()
                image.CacheOption = BitmapCacheOption.OnLoad
                image.CreateOptions = BitmapCreateOptions.IgnoreImageCache
                image.UriSource = New Uri(pathVal)
                image.EndInit()
                image.Freeze()
                Return image
            Catch ex As Exception
                AddLog("warn", LanguageService.TranslateFormat("声库图片无法解码：{0}", ex.Message))
                Return Nothing
            End Try
        End Function

        Private Shared Function LoadAppIcon() As ImageSource
            Try
                Dim image = New BitmapImage()
                image.BeginInit()
                image.CacheOption = BitmapCacheOption.OnLoad
                image.CreateOptions = BitmapCreateOptions.IgnoreImageCache
                image.UriSource = New Uri("pack://application:,,,/Assets/VocalB1.ico", UriKind.Absolute)
                image.EndInit()
                image.Freeze()
                Return image
            Catch
                Return Nothing
            End Try
        End Function

        Private Sub AddLibraryItem(entry As LibraryEntry)
            If entry Is Nothing OrElse ActiveLyric Is Nothing Then Return
            Dim start = If(ActiveLyric.Segments.Count = 0, 1.0, ActiveLyric.Segments.Max(Function(s) s.BeatEnd))
            CreateSegmentAt(start, start + DefaultLyricUnitBeats, 62)
        End Sub

        Private Sub ImportDictionary()
            Dim dialog = New OpenFileDialog With {
                .Title = "导入用户字典",
                .Filter = "用户字典 (*.json)|*.json|所有文件 (*.*)|*.*"
            }
            If dialog.ShowDialog() <> True Then Return
            Try
                Dim dictionary = DictionaryJson.Load(dialog.FileName)
                ApplyDictionary(dictionary, dialog.FileName)
                AddLogFormat("info", "已导入字典「{0}」（{1} 条）。", dictionary.Name, dictionary.Entries.Count)
                For Each issue In dictionary.Validate()
                    AddLog("warn", "字典：" & issue)
                Next
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub LoadDefaultDictionary()
            Dim dictionary = DefaultDictionary.Create()
            ApplyDictionary(dictionary, Nothing)
            AddLog("info", LanguageService.TranslateFormat("内置字典已加载（{0} 条）。", dictionary.Entries.Count))
        End Sub

        Private Sub ApplyDictionary(dictionary As UserDictionary, pathVal As String)
            _dictionary = dictionary
            _dictionaryPath = pathVal
            DictionaryEntries.Clear()
            For Each entry In dictionary.Entries
                DictionaryEntries.Add(New DictionaryEntryRow(entry))
            Next
            OnPropertyChanged(NameOf(DictionaryName))
            OnPropertyChanged(NameOf(DictionaryPathText))
            SelectedDictionaryEntry = DictionaryEntries.FirstOrDefault()
        End Sub

        Private Function ResolveDictionaryLibraryRoot() As String
            If _dictionary Is Nothing OrElse String.IsNullOrWhiteSpace(_dictionary.LibraryRoot) Then Return LibraryRoot
            Dim own = _dictionary.LibraryRoot
            If Path.IsPathRooted(own) Then Return own
            Dim dir = If(String.IsNullOrWhiteSpace(_dictionaryPath), Nothing, Path.GetDirectoryName(_dictionaryPath))
            Return If(dir Is Nothing, own, Path.Combine(dir, own))
        End Function

        Private Sub InsertDictionaryEntry()
            If _dictionary Is Nothing OrElse SelectedDictionaryEntry Is Nothing OrElse ActiveLyric Is Nothing Then Return
            Try
                PushUndo()
                Dim entry = SelectedDictionaryEntry.Model
                Dim start = If(ActiveLyric.Segments.Count = 0, DictionaryStartBeat, ActiveLyric.Segments.Max(Function(s) s.BeatEnd))
                Dim segs = DictionaryResolver.Resolve(
                    entry,
                    If(String.IsNullOrWhiteSpace(_dictionaryPath), Nothing, Path.GetDirectoryName(_dictionaryPath)),
                    ResolveDictionaryLibraryRoot(),
                    start,
                    DictionaryBeats,
                    DictionaryDstPitch,
                    _dictionary.DefaultSrcPitch)

                ActiveLyric.Segments.AddRange(segs)
                ActiveLyric.Segments.Sort(Function(a, b) a.BeatStart.CompareTo(b.BeatStart))
                For Each seg In segs
                    seg.Phoneme = Path.GetFileNameWithoutExtension(seg.Audio)
                    ActiveLyric.AddPitchAnchor(seg)
                Next
                LyricPhraseComposer.SyncWithSegments(ActiveLyric.Phrase, ActiveLyric)
                _rollRevision += 1
                OnPropertyChanged(NameOf(RollRevision))
                RefreshSegments()
                RefreshLyricUnits()
                AddLogFormat("info", "插入字典条目「{0}」：{1} 段。", entry.Text, segs.Count)
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        ' ------------------------------------------------------------------
        ' Asset import / export
        ' ------------------------------------------------------------------
        Private Sub ExportLyricAsset()
            Dim row = SelectedLyric
            If row Is Nothing Then Return
            Dim dialog = New SaveFileDialog With {
                .Title = "导出歌词数据块",
                .Filter = LanguageService.Translate("歌词数据块 (*.vblyric.json)|*.vblyric.json|JSON (*.json)|*.json"),
                .FileName = SafeFileName(row.Name) & ".vblyric.json"
            }
            If dialog.ShowDialog() <> True Then Return
            Try
                File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(row.Model, ProjectJson.WriteOptions))
                AddLog("info", LanguageService.TranslateFormat("歌词数据块已导出：{0}", dialog.FileName))
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub ImportLyricAsset()
            Dim dialog = New OpenFileDialog With {
                .Title = "导入歌词数据块",
                .Filter = LanguageService.Translate("歌词数据块 (*.vblyric.json)|*.vblyric.json|UTAU 序列 (*.ust)|*.ust|JSON (*.json)|*.json|所有文件 (*.*)|*.*")
            }
            If dialog.ShowDialog() <> True Then Return
            Try
                Dim lyric As LyricDocument
                If String.Equals(Path.GetExtension(dialog.FileName), ".ust", StringComparison.OrdinalIgnoreCase) Then
                    lyric = ImportUstLyric(dialog.FileName)
                Else
                    lyric = JsonSerializer.Deserialize(Of LyricDocument)(File.ReadAllText(dialog.FileName), ProjectJson.ReadOptions)
                    If lyric Is Nothing Then Throw New InvalidDataException(LanguageService.Translate("歌词文件为空。"))
                End If
                AddImportedLyric(lyric)
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Public Sub ImportUstFromPath(pathVal As String)
            If Not CanEdit Then Return
            Try
                AddImportedLyric(ImportUstLyric(pathVal))
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub AddImportedLyric(lyric As LyricDocument)
            lyric.Id = Guid.NewGuid().ToString("N")
            lyric.Name = ProjectDocument.UniqueName(lyric.Name, _project.Lyrics.Select(Function(l) l.Name))
            PushUndo()
            _project.Lyrics.Add(lyric)

            _selectedLyric = New LyricRow(lyric)
            If _selectedSinger IsNot Nothing Then
                _selectedSinger.Model.LyricId = lyric.Id
                _selectedSinger.Refresh()
                OnPropertyChanged(NameOf(SelectedSingerLyric))
                AddLog("info", LanguageService.TranslateFormat("已将歌手「{0}」的歌词切换为「{1}」。", _selectedSinger.Model.Name, lyric.Name))
            End If

            RebuildRows()
            AddLog("info", LanguageService.TranslateFormat("歌词数据块已导入：{0}", lyric.Name))
        End Sub

        Private Function ImportUstLyric(pathVal As String) As LyricDocument
            Dim transition = Math.Round(0.25 * FramesPerBeatConstant / Math.Max(1.0, _project.Bpm))
            Dim result = UstLyricImporter.ImportFile(pathVal, transition)
            AddLog("info", LanguageService.TranslateFormat("UST 已解析：{0} 个发音音符，{1} 个休止。", result.NoteCount, result.RestCount))
            If result.Tempo.HasValue AndAlso Math.Abs(result.Tempo.Value - _project.Bpm) > 0.01 Then
                AddLog("warn", LanguageService.TranslateFormat("UST 速度 {0} BPM 与工程速度 {1} BPM 不同：拍位按四分音符换算，工程速度未改动。", result.Tempo.Value, _project.Bpm))
            End If
            Return result.Lyric
        End Function

        Private Sub ExportParameterAsset()
            Dim row = SelectedParameterSet
            If row Is Nothing Then Return
            Dim dialog = New SaveFileDialog With {
                .Title = "导出参数数据块",
                .Filter = LanguageService.Translate("参数数据块 (*.vbparam.json)|*.vbparam.json|JSON (*.json)|*.json"),
                .FileName = SafeFileName(row.Name) & ".vbparam.json"
            }
            If dialog.ShowDialog() <> True Then Return
            Try
                File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(row.Model, ProjectJson.WriteOptions))
                AddLog("info", LanguageService.TranslateFormat("参数数据块已导出：{0}", dialog.FileName))
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub ImportParameterAsset()
            Dim dialog = New OpenFileDialog With {
                .Title = "导入参数数据块",
                .Filter = LanguageService.Translate("参数数据块 (*.vbparam.json)|*.vbparam.json|JSON (*.json)|*.json|所有文件 (*.*)|*.*")
            }
            If dialog.ShowDialog() <> True Then Return
            Try
                Dim parameters = JsonSerializer.Deserialize(Of ParameterSet)(File.ReadAllText(dialog.FileName), ProjectJson.ReadOptions)
                If parameters Is Nothing Then Throw New InvalidDataException(LanguageService.Translate("参数文件为空。"))
                parameters.Id = Guid.NewGuid().ToString("N")
                parameters.Name = ProjectDocument.UniqueName(parameters.Name, _project.ParameterSets.Select(Function(p) p.Name))
                PushUndo()
                _project.ParameterSets.Add(parameters)
                RebuildRows()
                AddLog("info", LanguageService.TranslateFormat("参数数据块已导入：{0}", parameters.Name))
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub ExportTimbre()
            If ActiveParameterSet Is Nothing Then Return
            Dim dialog = New SaveFileDialog With {
                .Title = "导出音色参数",
                .Filter = LanguageService.TranslateFormat("音色参数 (*{0})|*{0}|JSON (*.json)|*.json", TimbreProfile.FileExtension),
                .FileName = SafeFileName(ActiveParameterSet.Name) & TimbreProfile.FileExtension
            }
            If dialog.ShowDialog() <> True Then Return
            Try
                TimbreProfile.From(ActiveParameterSet.Base).Save(dialog.FileName)
                AddLog("info", LanguageService.TranslateFormat("音色参数已导出：{0}", dialog.FileName))
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub ImportTimbre()
            If ActiveParameterSet Is Nothing Then Return
            Dim dialog = New OpenFileDialog With {
                .Title = "导入音色参数",
                .Filter = LanguageService.TranslateFormat("音色参数 (*{0})|*{0}|JSON (*.json)|*.json|所有文件 (*.*)|*.*", TimbreProfile.FileExtension)
            }
            If dialog.ShowDialog() <> True Then Return
            Try
                Dim profile = TimbreProfile.Load(dialog.FileName)
                PushUndo()
                For Each item In profile.ApplyTo(ActiveParameterSet.Base)
                    AddLog("warn", LanguageService.TranslateFormat("音色导入跳过：{0}", item))
                Next
                OnPropertyChanged(NameOf(BaseValue))
                AddLog("info", "音色参数已导入。")
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Async Function AnalyzeVoicebankAsync() As Task
            Dim singer = SelectedSinger?.Model
            If singer Is Nothing OrElse String.IsNullOrWhiteSpace(singer.LibraryRoot) Then
                ReportError(New StageException(NameOf(MainViewModel), "analyze-voicebank", LanguageService.Translate("请先为歌手选择声库。")))
                Return
            End If

            VoicebankAnalysisCache.Invalidate(singer.LibraryRoot)
            Dim measured = Await EnsureVoicebankAnalysisAsync(singer, force:=True).ConfigureAwait(True)
            If Not measured Then
                ReportError(New StageException("VoicebankAnalyzer", "run", LanguageService.Translate("声库分解失败，详见日志。")))
                Return
            End If

            Dim lyric = _project.FindLyric(singer.LyricId)
            If lyric IsNot Nothing Then ReportVoicebankIssues(lyric, singer)
            RefreshFormantInfo()
        End Function

        ' ------------------------------------------------------------------
        ' Render & playback (Python engine untouched; effects & instruments wrap WAVs)
        ' ------------------------------------------------------------------
        Private Async Function RenderAsync() As Task
            If IsBusy Then Return

            Dim hasSolo = _project.Singers.Any(Function(s) s.Enabled AndAlso s.Solo)
            Dim singersToRender = _project.Singers.Where(Function(s) s.Enabled AndAlso (Not hasSolo OrElse s.Solo)).ToList()
            Dim instrumentsToRender = _project.InstrumentTracks.Where(Function(t) t.Enabled).ToList()
            If singersToRender.Count = 0 AndAlso instrumentsToRender.Count = 0 Then
                ReportError(New StageException(NameOf(MainViewModel), "render", LanguageService.Translate("没有启用的歌手或乐器轨。")))
                Return
            End If

            _renderCts = New CancellationTokenSource()
            IsBusy = True
            SetStatus("渲染 {0} 个歌手 / {1} 个乐器…", singersToRender.Count, instrumentsToRender.Count)

            Try
                For Each singer In singersToRender
                    If Not Await EnsureVoicebankAnalysisAsync(singer, _renderCts.Token).ConfigureAwait(True) Then
                        ReportError(New StageException("VoicebankAnalyzer", "analyze", LanguageService.TranslateFormat("歌手「{0}」的声库分解失败，详见日志。", singer.Name)))
                        Return
                    End If
                Next

                Dim issues = ProjectValidator.Validate(_project, checkAudioFiles:=True, isPluginAvailable:=AddressOf _services.Plugins.IsPluginActive)
                For Each issue In issues
                    AddLog(If(issue.Severity = ProjectIssueSeverity.Error, "error", "warn"), issue.Message)
                Next
                If ProjectValidator.HasError(issues) Then
                    ReportError(New StageException(NameOf(MainViewModel), "validate-render", LanguageService.Translate("工程校验未通过，详见日志。")))
                    Return
                End If

                If singersToRender.Count > 0 AndAlso Not _services.Engine.IsReady Then
                    StatusText = "正在启动 Python 引擎…"
                    AddLog("info", "正在启动 Python 引擎…")
                    Await _services.Engine.InitializeAsync(_renderCts.Token)
                    AddLog("info", "Python 引擎已就绪。")
                End If

                Dim stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss")
                Dim folder = Path.Combine(ProjectFactory.DefaultRenderDirectory(_services.Options.RepositoryRoot), "singers_" & stamp)
                Directory.CreateDirectory(folder)

                Dim bitDepth = 16
                Dim sampleRate = 44100
                If singersToRender.Count > 0 AndAlso singersToRender(0).ParameterSetId IsNot Nothing Then
                    Dim pset = _project.FindParameterSet(singersToRender(0).ParameterSetId)
                    If pset IsNot Nothing Then
                        bitDepth = pset.Base.BitDepth
                        sampleRate = pset.Base.SampleRate
                    End If
                End If

                Dim outputs = New List(Of String)()
                For i As Integer = 0 To singersToRender.Count - 1
                    Dim singer = singersToRender(i)
                    Dim planWarnings = New List(Of String)()
                    Dim plan = SingerRenderPlan.Build(_project, singer, i, singersToRender.Count, _services.Plugins, planWarnings)
                    For Each w In planWarnings
                        AddLog("warn", w)
                    Next

                    Dim rawOutput = Path.Combine(folder, $"singer_{i + 1:00}.wav")
                    Dim progress = New Progress(Of EngineEvent)(Sub(e)
                                                                    AddLog(If(e.Kind = EngineEventKind.Warning, "warn", "info"), $"[{singer.Name}] {e.Message}")
                                                                End Sub)
                    Dim result = Await _services.Engine.RenderAsync(New RenderRequest(_project, plan, rawOutput), progress, _renderCts.Token)

                    Dim finalSingerPath = result.OutputPath
                    If singer.Effects.Any(Function(ef) ef.Enabled) Then
                        Dim fxPath = Path.Combine(folder, $"singer_{i + 1:00}_fx.wav")
                        finalSingerPath = PluginAudioPipeline.ApplyEffectChain(
                            result.OutputPath,
                            fxPath,
                            singer.Effects,
                            AddressOf ResolveAudioEffectProcessor,
                            Sub(msg) AddLog("warn", msg),
                            bitDepth)
                    End If
                    outputs.Add(finalSingerPath)
                    AddLog("info", LanguageService.TranslateFormat("歌手「{0}」完成：{1:0.0}s。", singer.Name, result.DurationSeconds))
                Next

                ' Render virtual instrument tracks ("其他乐器")
                Dim totalDurationSec = Math.Max(1.0, _project.TotalBeats * 60.0 / Math.Max(1.0, _project.Bpm))
                For j As Integer = 0 To instrumentsToRender.Count - 1
                    Dim track = instrumentsToRender(j)
                    Dim instPlugin = _services.Plugins.FindInstrumentPlugin(track.PluginId)
                    If instPlugin Is Nothing Then
                        AddLogFormat("warn", "乐器轨「{0}」引用插件「{1}」未安装或已禁用，已跳过。", track.Name, track.PluginId)
                        Continue For
                    End If

                    Try
                        Dim rendered = instPlugin.RenderNotes(track.InstrumentId, track.Notes, _project.Bpm, sampleRate, totalDurationSec, track.ConfigJson)
                        If rendered IsNot Nothing AndAlso rendered.Left IsNot Nothing AndAlso rendered.Left.Length > 0 Then
                            Dim instWav = Path.Combine(folder, $"instrument_{j + 1:00}.wav")
                            PluginAudioPipeline.WriteInstrumentTrackWav(instWav, rendered.Left, rendered.Right, rendered.SampleRate, track.MixGain, track.Pan, bitDepth)
                            outputs.Add(instWav)
                            AddLogFormat("info", "乐器轨「{0}」渲染完成（{1:0.0}s）。", track.Name, rendered.Left.Length / CDbl(Math.Max(1, rendered.SampleRate)))
                        End If
                    Catch ex As Exception
                        AddLogFormat("warn", "乐器轨「{0}」渲染异常已跳过：{1}", track.Name, ex.Message)
                    End Try
                Next

                If outputs.Count = 0 Then
                    ReportError(New StageException(NameOf(MainViewModel), "mix", "没有任何有效的音频轨可输出。"))
                    Return
                End If

                Dim mixPath = Path.Combine(ProjectFactory.DefaultRenderDirectory(_services.Options.RepositoryRoot), $"render_{stamp}.wav")
                TrackMixer.Mix(outputs, mixPath, bitDepth)

                If _project.MasterEffects.Any(Function(ef) ef.Enabled) Then
                    Dim masterPath = Path.Combine(ProjectFactory.DefaultRenderDirectory(_services.Options.RepositoryRoot), $"render_{stamp}_master.wav")
                    mixPath = PluginAudioPipeline.ApplyEffectChain(
                        mixPath,
                        masterPath,
                        _project.MasterEffects,
                        AddressOf ResolveAudioEffectProcessor,
                        Sub(msg) AddLog("warn", msg),
                        bitDepth)
                End If

                _lastStemPaths.Clear()
                _lastStemPaths.AddRange(outputs)
                _lastMixPath = If(EnsureBgmMix(mixPath), mixPath)
                OnPropertyChanged(NameOf(ActivePlaybackPath))
                RefreshBackgroundWaveform()
                TryCast(ExportStemsCommand, RelayCommand)?.RaiseCanExecuteChanged()

                Dim nc = _services.SwitchableEngine.NativeClient
                If _services.SwitchableEngine.ActiveBackend = EngineBackend.NativeC Then
                    RenderPerfText = LanguageService.TranslateFormat("耗时 {0} ms · 缓存命中 {1} · 峰值 {2:0.0} dBFS", nc.LastRenderElapsedMs, nc.LastCacheHits, nc.LastPeakDbfs)
                Else
                    RenderPerfText = LanguageService.Translate("Python 引擎渲染完成")
                End If

                SetPreviewInfo("{0} 个歌手 · {1} 个乐器 · {2}", singersToRender.Count, instrumentsToRender.Count, DateTime.Now.ToString("HH:mm:ss"))
                SetStatus("渲染完成：{0}", Path.GetFileName(_lastMixPath))
                AddLog("info", LanguageService.TranslateFormat("渲染完成：{0}", _lastMixPath))
            Catch ex As OperationCanceledException
                AddLog("warn", "渲染已取消。")
                StatusText = "渲染已取消"
            Catch ex As Exception
                ReportError(ex)
            Finally
                _renderCts?.Dispose()
                _renderCts = Nothing
                IsBusy = False
            End Try
        End Function

        Private Function ResolveAudioEffectProcessor(pluginId As String, effectId As String) As Action(Of Double(), Double(), Integer, String)
            Dim plugin = _services.Plugins.FindEffectPlugin(pluginId)
            If plugin Is Nothing Then Return Nothing
            Return Sub(left, right, sr, cfg) plugin.ProcessAudio(effectId, left, right, sr, cfg)
        End Function

        Private Sub TogglePlay()
            If IsPlaying Then
                StopPlayback()
                Return
            End If

            If String.IsNullOrWhiteSpace(_lastMixPath) OrElse Not File.Exists(_lastMixPath) Then
                AddLog("warn", "尚未渲染，无法播放。")
                Return
            End If

            Dim startBeat = If(PlayheadBeat.HasValue, PlayheadBeat.Value, 1.0)
            Dim seconds = Math.Max(0.0, (startBeat - 1) * 60.0 / Math.Max(1.0, _project.Bpm))
            _playbackSeconds = ReadDurationSeconds(_lastMixPath)
            LivePlaybackSeconds = seconds
            _services.Playback.Play(_lastMixPath, TimeSpan.FromSeconds(seconds))
            SyncWaveOutLoop()
            IsPlaying = True
            _playheadTimer.Start()
        End Sub

        Private Sub StopPlayback()
            _services.Playback.Stop()
            _playheadTimer.Stop()
            IsPlaying = False
            _playbackSeconds = 0
            LivePlaybackSeconds = 0
        End Sub

        Private Sub SyncPlayheadFromPlayback()
            If Not IsPlaying Then Return
            Dim seconds = _services.Playback.Position.TotalSeconds
            Dim currentBeat = 1.0 + seconds * _project.Bpm / 60.0

            If _metronomeEnabled Then
                Dim beatInt = CInt(Math.Floor(currentBeat - 1.0))
                If beatInt <> _lastMetronomeBeat AndAlso beatInt >= 0 Then
                    _lastMetronomeBeat = beatInt
                    Dim isAccent = (beatInt Mod Math.Max(1, _project.BeatsPerBar) = 0)
                    PreviewSynthPlayer.PlayMetronomeTick(isAccent)
                End If
            End If

            If _loopEnabled AndAlso _loopEndBeat > _loopStartBeat AndAlso currentBeat >= _loopEndBeat Then
                If TypeOf _services.Playback IsNot WaveOutPlayback Then
                    Dim loopStartSec = Math.Max(0.0, (_loopStartBeat - 1.0) * 60.0 / Math.Max(1.0, _project.Bpm))
                    _lastMetronomeBeat = -1
                    _services.Playback.Play(_lastMixPath, TimeSpan.FromSeconds(loopStartSec))
                    PlayheadBeat = _loopStartBeat
                    LivePlaybackSeconds = loopStartSec
                    Return
                End If
            End If

            Dim ended = (_playbackSeconds > 0 AndAlso seconds >= _playbackSeconds - 0.05) OrElse (Not _services.Playback.IsPlaying AndAlso seconds > 0.25)
            If ended Then
                FinishPlayback(rewind:=True)
                Return
            End If
            LivePlaybackSeconds = seconds
            PlayheadBeat = currentBeat
        End Sub

        Private Sub FinishPlayback(rewind As Boolean)
            _services.Playback.Stop()
            _playheadTimer.Stop()
            IsPlaying = False
            _playbackSeconds = 0
            LivePlaybackSeconds = 0
            If rewind Then PlayheadBeat = 1.0
        End Sub

        Private Shared Function ReadDurationSeconds(pathVal As String) As Double
            Try
                Return WavReader.ReadInfo(pathVal).DurationSeconds
            Catch
                Return 0
            End Try
        End Function

        Private Function EnsureBgmMix(vocalPath As String) As String
            Dim bgm = _project.BgmPath
            If String.IsNullOrWhiteSpace(bgm) OrElse Not File.Exists(bgm) Then Return Nothing

            Dim key = $"{vocalPath}|{bgm}|{_project.BgmStartBeat}|{_project.Bpm}"
            If _bgmMixPath IsNot Nothing AndAlso _bgmMixKey = key AndAlso File.Exists(_bgmMixPath) Then
                Return _bgmMixPath
            End If

            Try
                Dim dir = Path.Combine(If(Path.GetDirectoryName(vocalPath), "."), "bgm")
                Directory.CreateDirectory(dir)
                Dim output = Path.Combine(dir, Path.GetFileNameWithoutExtension(vocalPath) & "_bgm.wav")
                Dim seconds = _project.BgmStartBeat * 60.0 / Math.Max(1.0, _project.Bpm)
                BgmMixer.Mix(vocalPath, bgm, seconds, output)
                _bgmMixPath = output
                _bgmMixKey = key
                Return output
            Catch ex As Exception
                AddLog("warn", LanguageService.TranslateFormat("BGM 混合失败：{0}", ex.Message))
                Return Nothing
            End Try
        End Function

        Private Sub ImportBgm()
            Dim dialog = New OpenFileDialog With {
                .Title = "导入 BGM 伴奏",
                .Filter = LanguageService.Translate("WAV 音频 (*.wav)|*.wav|所有文件 (*.*)|*.*")
            }
            If dialog.ShowDialog() <> True Then Return
            SetBgm(dialog.FileName)
        End Sub

        Public Sub SetBgm(pathVal As String)
            Try
                Dim full = Path.GetFullPath(pathVal)
                Dim info = WavReader.ReadInfo(full)
                PushUndo()
                _project.BgmPath = full
                _project.BgmStartBeat = 0
                _bgmMixKey = Nothing
                OnPropertyChanged(NameOf(HasBgm))
                OnPropertyChanged(NameOf(BgmName))
                OnPropertyChanged(NameOf(BgmStartBeat))
                OnPropertyChanged(NameOf(BgmDurationBeats))
                TryCast(ClearBgmCommand, RelayCommand)?.RaiseCanExecuteChanged()
                RefreshBackgroundWaveform()
                SetStatus("已导入 BGM：{0}", BgmName)
                AddLog("info", LanguageService.TranslateFormat("BGM 已导入：{0}（{1} Hz，{2:0.0}s）。", full, info.SampleRate, info.DurationSeconds))
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Public Sub ClearBgm()
            If Not HasBgm Then Return
            PushUndo()
            _project.BgmPath = Nothing
            _project.BgmStartBeat = 0
            _bgmMixKey = Nothing
            OnPropertyChanged(NameOf(HasBgm))
            OnPropertyChanged(NameOf(BgmName))
            OnPropertyChanged(NameOf(BgmStartBeat))
            OnPropertyChanged(NameOf(BgmDurationBeats))
            TryCast(ClearBgmCommand, RelayCommand)?.RaiseCanExecuteChanged()
            RefreshBackgroundWaveform()
            StatusText = "已移除 BGM"
        End Sub

        ' ------------------------------------------------------------------
        ' Plugin management & extension actions
        ' ------------------------------------------------------------------
        Private Sub RefreshPluginCatalogUi()
            LoadedPlugins.Clear()
            For Each entry In _services.Plugins.Entries
                LoadedPlugins.Add(New PluginRow(entry, AddressOf TogglePluginEnabled))
            Next

            AvailablePluginNodes.Clear()
            For Each n In _services.Plugins.GetNodeItems()
                AvailablePluginNodes.Add(New PluginNodeChoiceRow(n))
            Next
            SelectedPluginNodeChoice = AvailablePluginNodes.FirstOrDefault()

            AvailableInstruments.Clear()
            For Each inst In _services.Plugins.GetInstruments()
                AvailableInstruments.Add(New InstrumentDescriptorRow(inst))
            Next
            SelectedInstrumentDescriptor = AvailableInstruments.FirstOrDefault()

            AvailableEffects.Clear()
            For Each ef In _services.Plugins.GetEffects()
                AvailableEffects.Add(New EffectDescriptorRow(ef))
            Next
            SelectedEffectDescriptor = AvailableEffects.FirstOrDefault()

            ScoreActions.Clear()
            For Each act In _services.Plugins.GetScoreActions()
                ScoreActions.Add(act)
            Next

            PluginMenuItems.Clear()
            For Each m In _services.Plugins.GetMenuItems()
                PluginMenuItems.Add(m)
            Next

            Dim prevViewId = _selectedPluginWorkspaceView?.Item.Descriptor.Id
            PluginWorkspaceViews.Clear()
            For Each wv In _services.Plugins.GetWorkspaceViews()
                Try
                    Dim elem = wv.Plugin.CreateWorkspaceView(wv.Descriptor.Id, _pluginHostContext)
                    If elem IsNot Nothing Then
                        PluginWorkspaceViews.Add(New WorkspaceViewTabRow(wv, elem))
                    End If
                Catch ex As Exception
                    AddLogFormat("warn", "插件扩展视图「{0}」创建失败：{1}", wv.Descriptor.Title, ex.Message)
                End Try
            Next
            SelectedPluginWorkspaceView = If(PluginWorkspaceViews.FirstOrDefault(Function(v) v.Item.Descriptor.Id = prevViewId), PluginWorkspaceViews.FirstOrDefault())

            OnPropertyChanged(NameOf(PluginsButtonText))
            TryCast(ImportWithPluginCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(ExportWithPluginCommand, RelayCommand)?.RaiseCanExecuteChanged()
        End Sub

        Private Sub TogglePluginEnabled(pluginId As String, enabled As Boolean)
            _services.Plugins.SetPluginEnabled(pluginId, enabled, _pluginHostContext, AddressOf AddLog)
            RefreshPluginCatalogUi()
            RebuildRows()
            BumpGraph()
        End Sub

        Private Sub ReloadPlugins()
            _services.Plugins.ReloadAll(_pluginHostContext, AddressOf AddLog)
            RefreshPluginCatalogUi()
            RebuildRows()
            BumpGraph()
            AddLog("info", "已重新扫描并加载插件。")
        End Sub

        Private Sub ImportCommunityPlugin()
            Dim dialog = New OpenFolderDialog With {
                .Title = "选择民间插件文件夹（需包含 plugin.json 与 .dll）"
            }
            If dialog.ShowDialog() <> True Then Return

            Try
                Dim installedPath = _services.Plugins.InstallCommunityPluginFolder(dialog.FolderName, _pluginHostContext, AddressOf AddLog)
                RefreshPluginCatalogUi()
                RebuildRows()
                BumpGraph()
                AddLogFormat("info", "民间插件已安装并加载：{0}", installedPath)
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub OpenPluginManager()
            Dim win = New PluginManagerWindow With {
                .DataContext = Me,
                .Owner = Application.Current?.MainWindow
            }
            win.ShowDialog()
        End Sub

        Private Sub RunScoreAction(item As LoadedScoreActionItem)
            If item Is Nothing Then Return
            Try
                item.Plugin.ExecuteScoreAction(item.Descriptor.Id, _pluginHostContext)
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub OpenPluginToolWindow(item As LoadedMenuItem)
            If item Is Nothing Then Return
            Try
                Dim win = item.Plugin.CreateToolWindow(item.Descriptor.Id, _pluginHostContext)
                If win IsNot Nothing Then
                    win.Owner = Application.Current?.MainWindow
                    win.Show()
                End If
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub ImportWithPlugin()
            Dim formats = _services.Plugins.GetImportFormats()
            If formats.Count = 0 Then Return

            Dim filter = String.Join("|", formats.Select(Function(f) f.Descriptor.Filter))
            Dim dialog = New OpenFileDialog With {
                .Title = "使用插件导入工程或歌词",
                .Filter = filter
            }
            If dialog.ShowDialog() <> True Then Return

            Dim chosen = If(dialog.FilterIndex >= 1 AndAlso dialog.FilterIndex <= formats.Count, formats(dialog.FilterIndex - 1), formats(0))
            Try
                Dim proj = chosen.Plugin.ImportProject(chosen.Descriptor.Id, dialog.FileName, _pluginHostContext)
                If proj IsNot Nothing Then
                    LoadProject(proj, Nothing)
                    AddLogFormat("info", "插件已导入工程：{0}", dialog.FileName)
                    Return
                End If

                Dim lyric = chosen.Plugin.ImportLyric(chosen.Descriptor.Id, dialog.FileName, _pluginHostContext)
                If lyric IsNot Nothing Then
                    AddImportedLyric(lyric)
                    Return
                End If

                AddLog("warn", "所选导入插件未能返回工程或歌词数据。")
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub ExportWithPlugin()
            Dim formats = _services.Plugins.GetExportFormats()
            If formats.Count = 0 Then Return

            Dim filter = String.Join("|", formats.Select(Function(f) f.Descriptor.Filter))
            Dim dialog = New SaveFileDialog With {
                .Title = "使用插件导出",
                .Filter = filter,
                .FileName = SafeFileName(_project.Name) & formats(0).Descriptor.Extension
            }
            If dialog.ShowDialog() <> True Then Return

            Dim chosen = If(dialog.FilterIndex >= 1 AndAlso dialog.FilterIndex <= formats.Count, formats(dialog.FilterIndex - 1), formats(0))
            Try
                chosen.Plugin.ExportProject(chosen.Descriptor.Id, _project.Clone(), dialog.FileName, _pluginHostContext)
                AddLogFormat("info", "插件导出成功：{0}", dialog.FileName)
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub AddInstrumentTrack()
            Dim desc = SelectedInstrumentDescriptor
            If desc Is Nothing OrElse Not CanEdit Then Return

            PushUndo()
            Dim track = New InstrumentTrackDocument With {
                .Name = ProjectDocument.UniqueName(desc.Item.Descriptor.Name, _project.InstrumentTracks.Select(Function(t) t.Name)),
                .PluginId = desc.Item.PluginId,
                .InstrumentId = desc.Item.Descriptor.Id,
                .ConfigJson = desc.Item.Descriptor.DefaultConfigJson,
                .Enabled = True
            }
            track.Notes.Add(New InstrumentNote With {.BeatStart = 1.0, .BeatEnd = 2.0, .MidiNote = 60, .Velocity = 0.8, .Label = "C4"})
            track.Notes.Add(New InstrumentNote With {.BeatStart = 2.0, .BeatEnd = 3.0, .MidiNote = 64, .Velocity = 0.8, .Label = "E4"})
            track.Notes.Add(New InstrumentNote With {.BeatStart = 3.0, .BeatEnd = 4.0, .MidiNote = 67, .Velocity = 0.85, .Label = "G4"})
            _project.InstrumentTracks.Add(track)
            RebuildRows()
            SelectedInstrumentTrack = InstrumentTracks.FirstOrDefault(Function(r) r.Id = track.Id)
            AddLogFormat("info", "已添加乐器轨「{0}」。", track.Name)
            _pluginHostContext.RaiseProjectChanged()
        End Sub

        Private Sub RemoveInstrumentTrack()
            Dim row = SelectedInstrumentTrack
            If row Is Nothing OrElse Not CanEdit Then Return
            PushUndo()
            _project.InstrumentTracks.Remove(row.Model)
            RebuildRows()
            _pluginHostContext.RaiseProjectChanged()
        End Sub

        Private Sub AddInstrumentDemoNotes()
            Dim row = SelectedInstrumentTrack
            If row Is Nothing OrElse Not CanEdit Then Return
            PushUndo()
            Dim baseBeat = If(row.Model.Notes.Count = 0, 1.0, row.Model.Notes.Max(Function(n) n.BeatEnd))
            row.Model.Notes.Add(New InstrumentNote With {.BeatStart = baseBeat, .BeatEnd = baseBeat + 1.0, .MidiNote = 60, .Velocity = 0.85, .Label = "C4"})
            row.Model.Notes.Add(New InstrumentNote With {.BeatStart = baseBeat + 1.0, .BeatEnd = baseBeat + 2.0, .MidiNote = 67, .Velocity = 0.85, .Label = "G4"})
            row.Refresh()
            _pluginHostContext.RaiseProjectChanged()
        End Sub

        Private Sub AddMasterEffect()
            Dim desc = SelectedEffectDescriptor
            If desc Is Nothing OrElse Not CanEdit Then Return
            PushUndo()
            Dim slot = New AudioEffectSlot With {
                .PluginId = desc.Item.PluginId,
                .EffectId = desc.Item.Descriptor.Id,
                .DisplayName = desc.Item.Descriptor.Name,
                .ConfigJson = desc.Item.Descriptor.DefaultConfigJson,
                .Enabled = True
            }
            _project.MasterEffects.Add(slot)
            RebuildRows()
            SelectedMasterEffect = MasterEffects.FirstOrDefault(Function(r) r.Model.Id = slot.Id)
            _pluginHostContext.RaiseProjectChanged()
        End Sub

        Private Sub RemoveMasterEffect()
            Dim row = SelectedMasterEffect
            If row Is Nothing OrElse Not CanEdit Then Return
            PushUndo()
            _project.MasterEffects.Remove(row.Model)
            RebuildRows()
            _pluginHostContext.RaiseProjectChanged()
        End Sub

        Private Sub RefreshActiveInstrumentEditor()
            Dim row = SelectedInstrumentTrack
            If row Is Nothing Then
                ActiveInstrumentEditor = Nothing
                Return
            End If
            Dim plugin = _services.Plugins.FindInstrumentPlugin(row.Model.PluginId)
            If plugin Is Nothing Then
                ActiveInstrumentEditor = Nothing
                Return
            End If
            Try
                ActiveInstrumentEditor = plugin.CreateInstrumentEditor(row.Model.InstrumentId, row.Model.ConfigJson,
                    Sub(newJson)
                        PushUndo()
                        row.Model.ConfigJson = newJson
                    End Sub)
            Catch
                ActiveInstrumentEditor = Nothing
            End Try
        End Sub

        Private Sub RefreshActiveEffectEditor()
            Dim row = SelectedMasterEffect
            If row Is Nothing Then
                ActiveEffectEditor = Nothing
                Return
            End If
            Dim plugin = _services.Plugins.FindEffectPlugin(row.Model.PluginId)
            If plugin Is Nothing Then
                ActiveEffectEditor = Nothing
                Return
            End If
            Try
                ActiveEffectEditor = plugin.CreateEffectEditor(row.Model.EffectId, row.Model.ConfigJson,
                    Sub(newJson)
                        PushUndo()
                        row.Model.ConfigJson = newJson
                    End Sub)
            Catch
                ActiveEffectEditor = Nothing
            End Try
        End Sub

        ' ------------------------------------------------------------------
        ' Misc UI
        ' ------------------------------------------------------------------
        Private Sub ToggleRollMode()
            RollMode = If(RollMode = PianoRollMode.Notes, PianoRollMode.PitchLine, PianoRollMode.Notes)
        End Sub

        Private Sub ToggleTheme()
            _isLightTheme = Not _isLightTheme
            _preferences.ThemeMode = If(_isLightTheme, "Light", "Dark")
            _preferences.IsLightTheme = _isLightTheme
            _preferences.Save()
            ThemeManager.ApplyMode(_preferences.ThemeMode, _preferences.AccentPreset, _preferences.BackdropMode, _preferences.CustomAccentHex, _preferences.CardCornerRadius)
            OnPropertyChanged(NameOf(ThemeToggleText))
            OnPropertyChanged(NameOf(CurrentThemeModeLabel))
        End Sub

        Private Sub SetThemeMode(mode As String)
            If String.IsNullOrWhiteSpace(mode) Then Return
            _preferences.ThemeMode = mode
            ThemeManager.ApplyMode(mode, _preferences.AccentPreset, _preferences.BackdropMode, _preferences.CustomAccentHex, _preferences.CardCornerRadius)
            _isLightTheme = ThemeManager.IsLight
            _preferences.IsLightTheme = _isLightTheme
            _preferences.Save()
            OnPropertyChanged(NameOf(ThemeToggleText))
            OnPropertyChanged(NameOf(CurrentThemeModeLabel))
        End Sub

        Private Sub SetAccentPreset(preset As String)
            If String.IsNullOrWhiteSpace(preset) Then Return
            _preferences.AccentPreset = preset
            _preferences.CustomAccentHex = String.Empty
            _customAccentHexInput = String.Empty
            _preferences.Save()
            ThemeManager.ApplyMode(_preferences.ThemeMode, preset, _preferences.BackdropMode, String.Empty, _preferences.CardCornerRadius)
            OnPropertyChanged(NameOf(CustomAccentHexInput))
            OnPropertyChanged(NameOf(CurrentAccentLabel))
        End Sub

        Private Sub SetCustomAccentHex(rawHex As String)
            Dim parsed As Color
            If Not ThemeManager.TryParseHexColor(rawHex, parsed) Then
                AddLogFormat("warn", "无效的颜色代码：{0}（请输入 #RRGGBB）", rawHex)
                Return
            End If
            Dim normalized = $"#{parsed.R:X2}{parsed.G:X2}{parsed.B:X2}"
            _preferences.CustomAccentHex = normalized
            _customAccentHexInput = normalized
            _preferences.Save()
            ThemeManager.ApplyMode(_preferences.ThemeMode, _preferences.AccentPreset, _preferences.BackdropMode, normalized, _preferences.CardCornerRadius)
            OnPropertyChanged(NameOf(CustomAccentHexInput))
            OnPropertyChanged(NameOf(CurrentAccentLabel))
        End Sub

        Private Sub SetBackdropMode(mode As String)
            If String.IsNullOrWhiteSpace(mode) Then Return
            _preferences.BackdropMode = mode
            _preferences.Save()
            ThemeManager.ApplyMode(_preferences.ThemeMode, _preferences.AccentPreset, mode, _preferences.CustomAccentHex, _preferences.CardCornerRadius)
            OnPropertyChanged(NameOf(CurrentBackdropLabel))
        End Sub

        Private Sub SetCardCornerRadius(rawRadius As String)
            Dim r As Double
            If Not Double.TryParse(rawRadius, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, r) Then Return
            _preferences.CardCornerRadius = Math.Clamp(r, 0.0, 16.0)
            _preferences.Save()
            ThemeManager.ApplyMode(_preferences.ThemeMode, _preferences.AccentPreset, _preferences.BackdropMode, _preferences.CustomAccentHex, _preferences.CardCornerRadius)
        End Sub

        Private Sub SetUiScale(rawScale As String)
            Dim sc As Double
            If Not Double.TryParse(rawScale, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, sc) Then Return
            _preferences.UiScale = Math.Clamp(sc, 0.85, 1.2)
            _preferences.Save()
            OnPropertyChanged(NameOf(UiScale))
        End Sub

        Public Sub ApplyLayoutPreset(preset As String)
            Select Case preset
                Case "Focus"
                    _preferences.ShowLeftPanel = True
                    _preferences.ShowRightPanel = False
                Case "Zen"
                    _preferences.ShowLeftPanel = False
                    _preferences.ShowRightPanel = False
                Case Else
                    _preferences.ShowLeftPanel = True
                    _preferences.ShowRightPanel = True
            End Select
            _preferences.Save()
            OnPropertyChanged(NameOf(ShowLeftPanel))
            OnPropertyChanged(NameOf(ShowRightPanel))
            RaiseEvent LayoutChanged(Me, EventArgs.Empty)
        End Sub

        Private Sub ResetAppearance()
            _preferences.ResetToDefaults()
            _customAccentHexInput = String.Empty
            MotionHelper.Enabled = _preferences.MotionEnabled
            ThemeManager.ApplyMode(_preferences.ThemeMode, _preferences.AccentPreset, _preferences.BackdropMode, _preferences.CustomAccentHex, _preferences.CardCornerRadius)
            _isLightTheme = ThemeManager.IsLight
            OnPropertyChanged(NameOf(ThemeToggleText))
            OnPropertyChanged(NameOf(CurrentThemeModeLabel))
            OnPropertyChanged(NameOf(CustomAccentHexInput))
            OnPropertyChanged(NameOf(CurrentAccentLabel))
            OnPropertyChanged(NameOf(CurrentBackdropLabel))
            OnPropertyChanged(NameOf(UiScale))
            OnPropertyChanged(NameOf(MotionEnabled))
            OnPropertyChanged(NameOf(ShowLeftPanel))
            OnPropertyChanged(NameOf(ShowRightPanel))
            RaiseEvent LayoutChanged(Me, EventArgs.Empty)
            AddLog("info", "已恢复默认外观与工作区布局。")
        End Sub

        Private Sub OpenAppearanceSettings()
            Dim win = New AppearanceSettingsWindow With {
                .DataContext = Me,
                .Owner = Application.Current?.MainWindow
            }
            win.ShowDialog()
        End Sub

        Private Sub RebuildLanguages()
            Dim ready = _languageReady
            _languageReady = False
            Languages.Clear()
            For Each pack In LanguageService.Available
                Languages.Add(New LanguageRow(pack))
            Next
            _selectedLanguage = If(Languages.FirstOrDefault(Function(r) r.Pack.Code = LanguageService.Current.Code), Languages.FirstOrDefault())
            OnPropertyChanged(NameOf(SelectedLanguage))
            _languageReady = ready
        End Sub

        Private Sub ImportLanguagePack()
            Dim dialog = New OpenFileDialog With {
                .Title = "导入语言包",
                .Filter = "JSON 语言包 (*.json)|*.json|所有文件 (*.*)|*.*"
            }
            If dialog.ShowDialog() <> True Then Return
            Dim errMsg As String = Nothing
            Dim pack = LanguageService.Import(dialog.FileName, errMsg)
            If pack Is Nothing Then
                AddLog("error", LanguageService.TranslateFormat("语言包导入失败：{0}", errMsg))
                Return
            End If
            RebuildLanguages()
            RefreshLanguageText()
            AddLog("info", LanguageService.TranslateFormat("语言包已导入：{0}（{1}）", pack.Name, pack.Code))
        End Sub

        Public Sub RefreshLanguageText()
            OnPropertyChanged(NameOf(StatusText))
            OnPropertyChanged(NameOf(RenderPerfText))
            OnPropertyChanged(NameOf(PreviewInfo))
            OnPropertyChanged(NameOf(EngineInfo))
            OnPropertyChanged(NameOf(RollModeText))
            OnPropertyChanged(NameOf(ThemeToggleText))
            OnPropertyChanged(NameOf(CurrentThemeModeLabel))
            OnPropertyChanged(NameOf(CurrentAccentLabel))
            OnPropertyChanged(NameOf(CurrentBackdropLabel))
            OnPropertyChanged(NameOf(ProjectPathText))
            OnPropertyChanged(NameOf(DictionaryName))
            OnPropertyChanged(NameOf(DictionaryPathText))
            OnPropertyChanged(NameOf(LyricStatus))
            OnPropertyChanged(NameOf(GraphOwnerText))
            OnPropertyChanged(NameOf(NodeKinds))
            OnPropertyChanged(NameOf(BgmName))
            OnPropertyChanged(NameOf(UnitFormantInfo))
            OnPropertyChanged(NameOf(UnitFormantHint))
            OnPropertyChanged(NameOf(PluginsButtonText))
            For Each item In EngineBackends : item.Refresh() : Next
            For Each row In Singers : row.Refresh() : Next
            For Each row In Lyrics : row.Refresh() : Next
            For Each row In ParameterSets : row.Refresh() : Next
            For Each row In Segments : row.Refresh() : Next
            For Each row In LyricUnits : row.Refresh() : Next
            For Each row In ParameterKeyRows : row.RefreshText() : Next
            For Each row In VoicebankFields : row.Refresh() : Next
            For Each row In InstrumentTracks : row.Refresh() : Next
            For Each row In MasterEffects : row.Refresh() : Next
            _selectedNodeRow?.Refresh()
            BumpGraph()
            For Each row In DictionaryEntries : row.Refresh() : Next
        End Sub

        Private Sub OpenHelp()
            Dim root = _services.Options.RepositoryRoot
            Dim fileName As String
            Select Case LanguageService.Current.Code.ToLowerInvariant()
                Case "ja" : fileName = "README.ja.md"
                Case "zh" : fileName = "README.zh-CN.md"
                Case Else : fileName = "README.md"
            End Select
            Dim p = Path.Combine(root, fileName)
            If Not File.Exists(p) Then p = Path.Combine(root, "README.md")
            If Not File.Exists(p) Then
                AddLog("warn", LanguageService.TranslateFormat("未找到帮助文件：{0}", fileName))
                Return
            End If
            Try
                Process.Start(New ProcessStartInfo(p) With {.UseShellExecute = True})
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub AddLog(kind As String, message As String)
            Logs.Insert(0, New LogEntry(DateTime.Now, kind, LanguageService.Translate(message)))
            While Logs.Count > MaxLogEntries
                Logs.RemoveAt(Logs.Count - 1)
            End While
        End Sub

        Private Sub AddLogFormat(kind As String, template As String, ParamArray args As Object())
            Logs.Insert(0, New LogEntry(DateTime.Now, kind, LanguageService.TranslateFormat(template, args)))
            While Logs.Count > MaxLogEntries
                Logs.RemoveAt(Logs.Count - 1)
            End While
        End Sub

        Private Sub ReportError(ex As Exception)
            Dim err = If(TryCast(ex, StageException), New StageException(NameOf(MainViewModel), "command", ex.Message, ex))
            AddLog("error", err.Message)
            SetStatus("出错：{0} @ {1}", err.ClassName, err.Stage)
            MessageBox.Show(err.Message, LanguageService.Translate("VocalB1 错误"), MessageBoxButton.OK, MessageBoxImage.Error)
        End Sub

        Private Shared Function SafeFileName(name As String) As String
            For Each c In Path.GetInvalidFileNameChars()
                name = name.Replace(c, "_"c)
            Next
            Return If(String.IsNullOrWhiteSpace(name), "untitled", name)
        End Function

        Private Sub Dispatch(action As Action)
            Dim app = Application.Current
            If app IsNot Nothing AndAlso app.Dispatcher IsNot Nothing AndAlso Not app.Dispatcher.CheckAccess() Then
                app.Dispatcher.Invoke(action)
            Else
                action()
            End If
        End Sub

        Private Sub RaiseSelectionCommands()
            TryCast(RemoveSingerCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(DuplicateSingerCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(ToggleSingerFakeCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(RemoveLyricCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(DuplicateLyricCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(ToggleLyricFakeCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(RemoveParameterSetCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(DuplicateParameterSetCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(ToggleParameterFakeCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(ExportLyricAssetCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(ExportParameterAssetCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(ExportTimbreCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(ImportTimbreCommand, RelayCommand)?.RaiseCanExecuteChanged()
        End Sub

        Private Sub RaiseAllCommandStates()
            RaiseSelectionCommands()
            TryCast(UndoCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(RedoCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(CommitLyricCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(AddOutputNodeCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(AddNodeCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(AddPluginNodeCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(RemoveNodeCommand, RelayCommand)?.RaiseCanExecuteChanged()
            TryCast(ClearBgmCommand, RelayCommand)?.RaiseCanExecuteChanged()
        End Sub

        ' ------------------------------------------------------------------
        ' PluginHostContextAdapter
        ' ------------------------------------------------------------------
        Private NotInheritable Class PluginHostContextAdapter
            Implements IPluginHostContext

            Private ReadOnly _vm As MainViewModel

            Public Sub New(vm As MainViewModel)
                _vm = vm
            End Sub

            Public ReadOnly Property CurrentProject As ProjectDocument Implements IPluginHostContext.CurrentProject
                Get
                    Return _vm._project
                End Get
            End Property

            Public ReadOnly Property SelectedSinger As SingerDocument Implements IPluginHostContext.SelectedSinger
                Get
                    Return _vm.SelectedSinger?.Model
                End Get
            End Property

            Public ReadOnly Property SelectedLyric As LyricDocument Implements IPluginHostContext.SelectedLyric
                Get
                    Return _vm.ActiveLyric
                End Get
            End Property

            Public ReadOnly Property SelectedParameterSet As ParameterSet Implements IPluginHostContext.SelectedParameterSet
                Get
                    Return _vm.ActiveParameterSet
                End Get
            End Property

            Public ReadOnly Property RepositoryRoot As String Implements IPluginHostContext.RepositoryRoot
                Get
                    Return _vm._services.Options.RepositoryRoot
                End Get
            End Property

            Public ReadOnly Property PluginsDirectory As String Implements IPluginHostContext.PluginsDirectory
                Get
                    Return _vm._services.Plugins.PluginsDirectory
                End Get
            End Property

            Public Event ProjectChanged As EventHandler Implements IPluginHostContext.ProjectChanged
            Public Event SelectionChanged As EventHandler Implements IPluginHostContext.SelectionChanged

            Public Sub Log(level As String, message As String) Implements IPluginHostContext.Log
                _vm.Dispatch(Sub() _vm.AddLog(If(String.IsNullOrWhiteSpace(level), "info", level), message))
            End Sub

            Public Sub CommitProjectEdit(description As String, edit As Action(Of ProjectDocument)) Implements IPluginHostContext.CommitProjectEdit
                If edit Is Nothing OrElse Not _vm.CanEdit Then Return
                _vm.Dispatch(Sub()
                                 _vm.PushUndo()
                                 edit(_vm._project)
                                 _vm._rollRevision += 1
                                 _vm.OnPropertyChanged(NameOf(_vm.RollRevision))
                                 _vm.RebuildRows()
                                 _vm.AddLog("info", description)
                                 RaiseProjectChanged()
                             End Sub)
            End Sub

            Public Sub RequestRefresh() Implements IPluginHostContext.RequestRefresh
                _vm.Dispatch(Sub()
                                 _vm.RebuildRows()
                                 RaiseProjectChanged()
                             End Sub)
            End Sub

            Public Sub ShowMessage(title As String, message As String) Implements IPluginHostContext.ShowMessage
                _vm.Dispatch(Sub() MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information))
            End Sub

            Public Sub RaiseProjectChanged()
                RaiseEvent ProjectChanged(Me, EventArgs.Empty)
            End Sub

            Public Sub RaiseSelectionChanged()
                RaiseEvent SelectionChanged(Me, EventArgs.Empty)
            End Sub
        End Class

        ' ------------------------------------------------------------------
        ' Stems Export, Humming-to-Score, AutoSave & Undo History
        ' ------------------------------------------------------------------
        Private Sub ExportStems()
            If String.IsNullOrWhiteSpace(_lastMixPath) OrElse Not File.Exists(_lastMixPath) Then
                AddLog("warn", "请先渲染后再导出分轨。")
                Return
            End If

            Dim dlg = New OpenFolderDialog With {.Title = "选择分轨 (Stems) 输出文件夹"}
            If dlg.ShowDialog() <> True Then Return

            Try
                Dim outDir = dlg.FolderName
                Directory.CreateDirectory(outDir)
                Dim count = 0
                For Each stem In _lastStemPaths
                    If File.Exists(stem) Then
                        File.Copy(stem, Path.Combine(outDir, Path.GetFileName(stem)), overwrite:=True)
                        count += 1
                    End If
                Next
                File.Copy(_lastMixPath, Path.Combine(outDir, "master_mix.wav"), overwrite:=True)
                count += 1
                AddLogFormat("info", "分轨导出成功：共 {0} 个 WAV 文件已保存至 {1}", count, outDir)
                MessageBox.Show(
                    LanguageService.TranslateFormat("已成功导出 {0} 个分轨与总混 WAV 至：\n{1}", count, outDir),
                    LanguageService.Translate("分轨导出完成"),
                    MessageBoxButton.OK, MessageBoxImage.Information)
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub ImportHummingWav()
            If Not CanEdit OrElse ActiveLyric Is Nothing Then Return
            Dim dlg = New OpenFileDialog With {
                .Title = "选择哼唱/清唱参考 WAV 自动扒谱",
                .Filter = "WAV 音频 (*.wav)|*.wav"
            }
            If dlg.ShowDialog() <> True Then Return

            Try
                Dim imported = AudioToScoreConverter.Convert(dlg.FileName, _project.Bpm, "あ")
                PushUndo("哼唱自动扒谱")
                Dim target = ActiveLyric
                target.Segments.Clear()
                target.Segments.AddRange(imported.Segments)
                target.PitchRaster = imported.PitchRaster
                target.Phrase = LyricPhrase.FromSegments(target.Segments)
                _rollRevision += 1
                OnPropertyChanged(NameOf(RollRevision))
                RebuildRows()
                AddLogFormat("info", "哼唱扒谱完成：识别 {0} 个音符并写入「{1}」。", imported.Segments.Count, target.Name)
            Catch ex As Exception
                ReportError(ex)
            End Try
        End Sub

        Private Sub ShowUndoHistory()
            If _undoDescriptions.Count = 0 Then
                MessageBox.Show(LanguageService.Translate("当前暂无可撤销的历史步骤。"), LanguageService.Translate("撤销历史"), MessageBoxButton.OK, MessageBoxImage.Information)
                Return
            End If
            Dim lines = _undoDescriptions.AsEnumerable().Reverse().Take(25)
            MessageBox.Show(String.Join(Environment.NewLine, lines), LanguageService.TranslateFormat("最近撤销历史（共 {0} 步）", _undoStack.Count), MessageBoxButton.OK, MessageBoxImage.Information)
        End Sub

        Private Shared Function AutoSavePath() As String
            Dim dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VocalB1", "autosave")
            Return Path.Combine(dir, "recovery.vbp")
        End Function

        Private Sub TryAutoSave()
            If Not CanEdit OrElse IsBusy OrElse _undoStack.Count = 0 Then Return
            Try
                Dim p = AutoSavePath()
                Dim dir = Path.GetDirectoryName(p)
                If Not String.IsNullOrEmpty(dir) Then Directory.CreateDirectory(dir)
                ProjectJson.Save(_project, p, dir)
            Catch
            End Try
        End Sub

        Private Shared Sub ClearAutoSaveSnapshot()
            Try
                Dim p = AutoSavePath()
                If File.Exists(p) Then File.Delete(p)
            Catch
            End Try
        End Sub

        Private Sub OfferRecoveryIfPresent()
            Try
                Dim p = AutoSavePath()
                If Not File.Exists(p) Then Return
                Dim info = New FileInfo(p)
                If (DateTime.Now - info.LastWriteTime).TotalHours > 24 Then Return
                Dim res = MessageBox.Show(
                    LanguageService.TranslateFormat("检测到上次未保存的自动恢复快照（{0}），是否恢复？", info.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss")),
                    LanguageService.Translate("自动恢复工程"), MessageBoxButton.YesNo, MessageBoxImage.Question)
                If res = MessageBoxResult.Yes Then
                    Dim recovered = ProjectJson.Load(p, Path.GetDirectoryName(p))
                    LoadProject(recovered, Nothing)
                    AddLog("info", "已从自动备份恢复工程快照。")
                Else
                    ClearAutoSaveSnapshot()
                End If
            Catch
            End Try
        End Sub

        Private Sub RefreshBackgroundWaveform()
            Try
                Dim pathVal = If(HasBgm AndAlso File.Exists(_project.BgmPath), _project.BgmPath, _lastMixPath)
                If String.IsNullOrWhiteSpace(pathVal) OrElse Not File.Exists(pathVal) Then
                    BackgroundWaveform = Nothing
                    WaveformDurationBeats = 0
                    Return
                End If
                Dim data = _waveformProvider.Read(pathVal, 1024)
                Dim beatsPerSec = Math.Max(1.0, _project.Bpm) / 60.0
                WaveformStartBeat = If(HasBgm AndAlso pathVal = _project.BgmPath, 1.0 + _project.BgmStartBeat, 1.0)
                WaveformDurationBeats = Math.Max(0.0, data.DurationSeconds * beatsPerSec)
                BackgroundWaveform = data
            Catch
                BackgroundWaveform = Nothing
                WaveformDurationBeats = 0
            End Try
        End Sub

        Private Sub GenerateHarmony()
            Dim baseSinger = SelectedSinger?.Model
            Dim baseLyric = ActiveLyric
            If baseSinger Is Nothing OrElse baseLyric Is Nothing OrElse Not CanEdit Then Return

            Dim dlg = New Window With {
                .Title = LanguageService.Translate("一键和声"),
                .Width = 360,
                .SizeToContent = SizeToContent.Height,
                .WindowStartupLocation = WindowStartupLocation.CenterOwner,
                .Owner = Application.Current?.MainWindow,
                .ResizeMode = ResizeMode.NoResize,
                .Background = TryCast(Application.Current?.TryFindResource("BgBrush"), Brush)
            }
            Dim chosen As String = Nothing
            Dim stack = New System.Windows.Controls.StackPanel With {.Margin = New Thickness(18)}
            stack.Children.Add(New System.Windows.Controls.TextBlock With {
                .Text = LanguageService.TranslateFormat("基于歌手「{0}」生成和声/合唱音轨：", baseSinger.Name),
                .TextWrapping = TextWrapping.Wrap,
                .Margin = New Thickness(0, 0, 0, 12),
                .Foreground = TryCast(Application.Current?.TryFindResource("TextBrush"), Brush)
            })
            Dim addPreset = Sub(key As String, label As String)
                                Dim b = New System.Windows.Controls.Button With {.Content = LanguageService.Translate(label), .Margin = New Thickness(0, 0, 0, 6), .Padding = New Thickness(10, 6, 10, 6)}
                                AddHandler b.Click, Sub()
                                                        chosen = key
                                                        dlg.DialogResult = True
                                                    End Sub
                                stack.Children.Add(b)
                            End Sub
            addPreset("maj3", "大三度和声 (+4 半音 · 右声像)")
            addPreset("min3", "小三度和声 (+3 半音 · 右声像)")
            addPreset("fifth", "纯五度和声 (+7 半音 · 左声像)")
            addPreset("oct_up", "高八度和声 (+12 半音 · 轻混)")
            addPreset("doubler", "双轨立体声合唱 Doubler (左右微失谐)")
            dlg.Content = stack
            If dlg.ShowDialog() <> True OrElse String.IsNullOrEmpty(chosen) Then Return

            PushUndo("一键生成和声")
            Select Case chosen
                Case "maj3"
                    CreateHarmonyVariant(baseSinger, baseLyric, "大三度", 4.0, 0.0, 0.45, 0.62)
                Case "min3"
                    CreateHarmonyVariant(baseSinger, baseLyric, "小三度", 3.0, 0.0, 0.45, 0.62)
                Case "fifth"
                    CreateHarmonyVariant(baseSinger, baseLyric, "纯五度", 7.0, 0.0, -0.45, 0.58)
                Case "oct_up"
                    CreateHarmonyVariant(baseSinger, baseLyric, "高八度", 12.0, 0.0, 0.25, 0.48)
                Case "doubler"
                    CreateHarmonyVariant(baseSinger, baseLyric, "合唱左", -0.14, -0.025, -0.65, 0.58)
                    CreateHarmonyVariant(baseSinger, baseLyric, "合唱右", 0.14, 0.025, 0.65, 0.58)
            End Select

            RebuildRows()
            RefreshLibrary()
            RaiseAllCommandStates()
            _pluginHostContext.RaiseProjectChanged()
            AddLogFormat("info", "已基于「{0}」生成和声轨。", baseSinger.Name)
        End Sub

        Private Sub CreateHarmonyVariant(
            baseSinger As SingerDocument,
            baseLyric As LyricDocument,
            suffix As String,
            semitoneShift As Double,
            beatOffset As Double,
            panX As Double,
            mixGain As Double)

            Dim clonedLyric = baseLyric.Clone()
            clonedLyric.Id = Guid.NewGuid().ToString("N")
            clonedLyric.Name = ProjectDocument.UniqueName($"{baseLyric.Name} · {suffix}", _project.Lyrics.Select(Function(l) l.Name))

            Dim intShift = CInt(Math.Round(semitoneShift))
            For Each seg In clonedLyric.Segments
                seg.Id = Guid.NewGuid().ToString("N")
                seg.BeatStart = Math.Max(1.0, seg.BeatStart + beatOffset)
                seg.BeatEnd = Math.Max(seg.BeatStart + 0.125, seg.BeatEnd + beatOffset)
                Dim sSemi As Double
                If PitchMath.TryParseSemitones(seg.DstPitch, sSemi) AndAlso intShift <> 0 Then
                    seg.DstPitch = PitchMath.ToPitchName(sSemi + intShift)
                End If
            Next
            If clonedLyric.PitchRaster IsNot Nothing AndAlso clonedLyric.PitchRaster.HasValues Then
                clonedLyric.PitchRaster.ShiftRange(1.0, Math.Max(2.0, clonedLyric.TotalBeats + 2.0), beatOffset, semitoneShift)
            End If
            clonedLyric.Phrase = LyricPhrase.FromSegments(clonedLyric.Segments)
            _project.Lyrics.Add(clonedLyric)

            Dim clonedSinger = baseSinger.Clone()
            clonedSinger.Id = Guid.NewGuid().ToString("N")
            clonedSinger.Name = ProjectDocument.UniqueName($"{baseSinger.Name} ({suffix})", _project.Singers.Select(Function(s) s.Name))
            clonedSinger.LyricId = clonedLyric.Id
            clonedSinger.MixGain = mixGain
            clonedSinger.Enabled = True
            clonedSinger.Spatial.Enabled = True
            clonedSinger.Spatial.X.Clear()
            clonedSinger.Spatial.X.Add(New SpatialPoint With {.Beat = 1.0, .Value = Math.Clamp(panX, -1.0, 1.0)})
            _project.Singers.Add(clonedSinger)
        End Sub

        Private Sub OpenOtoEditor()
            Dim singer = SelectedSinger?.Model
            If singer Is Nothing OrElse String.IsNullOrWhiteSpace(singer.LibraryRoot) OrElse Not Directory.Exists(singer.LibraryRoot) Then
                ReportError(New StageException(NameOf(MainViewModel), "oto-editor", LanguageService.Translate("请先为当前歌手选择一个有效的声库目录。")))
                Return
            End If

            Dim win = New OtoEditorWindow(singer.LibraryRoot, _services.Playback)
            win.Owner = Application.Current?.MainWindow
            win.ShowDialog()
            If win.SavedAny Then
                VoicebankAnalysisCache.Invalidate(singer.LibraryRoot)
                VocalB1.Engine.Native.NativeEngineInterop.ClearWavCache()
                AddLogFormat("info", "已保存声库「{0}」的 oto.ini 校准并刷新缓存。", singer.Name)
            End If
        End Sub

        Private Sub ExportSubtitle()
            If ActiveLyric Is Nothing OrElse ActiveLyric.Segments.Count = 0 Then Return
            Dim dlg = New SaveFileDialog With {
                .Title = LanguageService.Translate("导出歌词字幕"),
                .Filter = "LRC 歌词字幕 (*.lrc)|*.lrc|SRT 字幕 (*.srt)|*.srt",
                .FileName = If(String.IsNullOrWhiteSpace(ActiveLyric.Name), "lyrics", ActiveLyric.Name) & ".lrc"
            }
            If dlg.ShowDialog() <> True Then Return

            Dim isSrt = String.Equals(Path.GetExtension(dlg.FileName), ".srt", StringComparison.OrdinalIgnoreCase)
            Dim content = If(isSrt, SubtitleExporter.ToSrt(ActiveLyric, Bpm), SubtitleExporter.ToLrc(ActiveLyric, Bpm))
            File.WriteAllText(dlg.FileName, content, New System.Text.UTF8Encoding(False))
            AddLogFormat("info", "已导出字幕文件：{0}", dlg.FileName)
        End Sub

        Private Async Function DetectBgmBpmAsync() As Task
            Dim path = _project.BgmPath
            If String.IsNullOrWhiteSpace(path) OrElse Not File.Exists(path) Then Return
            SetStatus("正在分析 BGM 节拍测速…")
            Dim detected = Await Task.Run(Function() BpmEstimator.EstimateBpm(path))
            PushUndo("BGM 自动测速 BPM")
            Bpm = detected
            SetStatus("BGM 测速完成：{0:0.#} BPM", detected)
            AddLogFormat("info", "已自动测得 BGM 速度：{0:0.#} BPM，并已应用到工程。", detected)
        End Function

        Public Async Function CheckForUpdatesAsync(Optional silent As Boolean = False) As Task
            If Not silent Then
                SetStatus("正在检查 GitHub 最新版 VocalB1-beta…")
            End If

            Dim info As RemoteReleaseInfo = Nothing
            Try
                info = Await GitHubUpdater.CheckLatestAsync().ConfigureAwait(True)
            Catch ex As Exception
                If Not silent Then
                    SetStatus("检查更新失败。")
                    MessageBox.Show(
                        LanguageService.TranslateFormat("无法连接 GitHub 获取更新信息：{0}", ex.Message),
                        LanguageService.Translate("检查更新"),
                        MessageBoxButton.OK, MessageBoxImage.Warning)
                End If
                Return
            End Try

            Dim timeText = If(info.UpdatedAtUtc <> DateTimeOffset.MinValue,
                info.UpdatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                LanguageService.Translate("未知时间"))
            Dim sizeMb = info.SizeBytes / 1048576.0

            If silent Then
                If info.HasUpdate Then
                    AddLogFormat("info", "检测到 GitHub 最新版本更新（{0}），可点击右上角「检查更新」一键升级。", timeText)
                    SetStatus("发现新版本更新（{0}），点击右上角更新图标升级。", timeText)
                End If
                Return
            End If

            If Not info.HasUpdate Then
                SetStatus("当前已是最新构建（{0}）。", timeText)
                Dim recheck = MessageBox.Show(
                    LanguageService.TranslateFormat("当前已是最新构建（发布时间：{0}，体积：{1:0.0} MB）。\n是否仍要重新下载并覆盖当前程序？", timeText, sizeMb),
                    LanguageService.Translate("检查更新"),
                    MessageBoxButton.YesNo, MessageBoxImage.Information)
                If recheck <> MessageBoxResult.Yes Then Return
            Else
                Dim prompt = MessageBox.Show(
                    LanguageService.TranslateFormat("发现 GitHub 最新版 VocalB1-beta（发布时间：{0}，体积：{1:0.0} MB）。\n是否立即下载并重启更新？", timeText, sizeMb),
                    LanguageService.Translate("发现新版本"),
                    MessageBoxButton.YesNo, MessageBoxImage.Question)
                If prompt <> MessageBoxResult.Yes Then Return
            End If

            If Not ConfirmDiscardChanges("更新并重启") Then Return

            Try
                IsBusy = True
                Dim progress = New Progress(Of Integer)(Sub(pct)
                                                            SetStatus("正在下载更新：{0}%", pct)
                                                        End Sub)
                Dim scriptPath = Await GitHubUpdater.DownloadAndPrepareUpdateAsync(info, progress).ConfigureAwait(True)
                SetStatus("更新包就绪，正在重启应用…")
                GitHubUpdater.LaunchUpdaterAndRestart(scriptPath)
                Application.Current?.Shutdown()
            Catch ex As Exception
                ReportError(ex)
            Finally
                IsBusy = False
            End Try
        End Function
    End Class

End Namespace
