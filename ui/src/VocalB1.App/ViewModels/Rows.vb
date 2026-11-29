Imports System.Globalization
Imports System.IO
Imports System.Windows
Imports VocalB1.App.Controls
Imports VocalB1.App.Infrastructure
Imports VocalB1.App.Services
Imports VocalB1.Core.Dictionaries
Imports VocalB1.Core.Models
Imports VocalB1.PluginHost
Imports VocalB1.PluginSdk

Namespace ViewModels

    ''' <summary>A lyric data-block row in the outliner; name edits write straight back to the model.</summary>
    Public NotInheritable Class LyricRow
        Inherits ObservableObject

        Public Sub New(model As LyricDocument)
            Me.Model = model
        End Sub

        Public ReadOnly Property Model As LyricDocument
        Public ReadOnly Property Id As String
            Get
                Return Model.Id
            End Get
        End Property

        Public Property Name As String
            Get
                Return Model.Name
            End Get
            Set(value As String)
                If Model.Name = value Then Return
                Model.Name = value
                OnPropertyChanged()
            End Set
        End Property

        Public Property FakeUser As Boolean
            Get
                Return Model.FakeUser
            End Get
            Set(value As Boolean)
                If Model.FakeUser = value Then Return
                Model.FakeUser = value
                OnPropertyChanged()
            End Set
        End Property

        Public ReadOnly Property Detail As String
            Get
                Return LanguageService.TranslateFormat("{0} 段 · {1} 拍", Model.Segments.Count, Model.TotalBeats)
            End Get
        End Property

        Public Sub Refresh()
            OnPropertyChanged(NameOf(Name))
            OnPropertyChanged(NameOf(FakeUser))
            OnPropertyChanged(NameOf(Detail))
        End Sub

        Public Overrides Function ToString() As String
            Return Model.Name
        End Function
    End Class

    ''' <summary>A parameter data-block row in the outliner.</summary>
    Public NotInheritable Class ParameterSetRow
        Inherits ObservableObject

        Public Sub New(model As ParameterSet)
            Me.Model = model
        End Sub

        Public ReadOnly Property Model As ParameterSet
        Public ReadOnly Property Id As String
            Get
                Return Model.Id
            End Get
        End Property

        Public Property Name As String
            Get
                Return Model.Name
            End Get
            Set(value As String)
                If Model.Name = value Then Return
                Model.Name = value
                OnPropertyChanged()
            End Set
        End Property

        Public Property FakeUser As Boolean
            Get
                Return Model.FakeUser
            End Get
            Set(value As Boolean)
                If Model.FakeUser = value Then Return
                Model.FakeUser = value
                OnPropertyChanged()
            End Set
        End Property

        Public ReadOnly Property Detail As String
            Get
                Return LanguageService.TranslateFormat("{0} 个节点 · {1} kHz", Model.Graph.Nodes.Count, Model.Base.SampleRate \ 1000)
            End Get
        End Property

        Public Sub Refresh()
            OnPropertyChanged(NameOf(Name))
            OnPropertyChanged(NameOf(FakeUser))
            OnPropertyChanged(NameOf(Detail))
        End Sub

        Public Overrides Function ToString() As String
            Return Model.Name
        End Function
    End Class

    ''' <summary>A singer data-block row.</summary>
    Public NotInheritable Class SingerRow
        Inherits ObservableObject

        Private ReadOnly _resolveLyricName As Func(Of String, String)
        Private ReadOnly _resolveParameterName As Func(Of String, String)
        Private ReadOnly _onChanged As Action

        Public Sub New(model As SingerDocument, resolveLyricName As Func(Of String, String), resolveParameterName As Func(Of String, String), Optional onChanged As Action = Nothing)
            Me.Model = model
            _resolveLyricName = resolveLyricName
            _resolveParameterName = resolveParameterName
            _onChanged = onChanged
        End Sub

        Public ReadOnly Property Model As SingerDocument
        Public ReadOnly Property Id As String
            Get
                Return Model.Id
            End Get
        End Property

        Public Property Name As String
            Get
                Return Model.Name
            End Get
            Set(value As String)
                If Model.Name = value Then Return
                Model.Name = value
                OnPropertyChanged()
                _onChanged?.Invoke()
            End Set
        End Property

        Public Property Enabled As Boolean
            Get
                Return Model.Enabled
            End Get
            Set(value As Boolean)
                If Model.Enabled = value Then Return
                Model.Enabled = value
                OnPropertyChanged()
                OnPropertyChanged(NameOf(Muted))
                OnPropertyChanged(NameOf(Detail))
                _onChanged?.Invoke()
            End Set
        End Property

        Public Property Muted As Boolean
            Get
                Return Not Model.Enabled
            End Get
            Set(value As Boolean)
                Enabled = Not value
            End Set
        End Property

        Public Property Solo As Boolean
            Get
                Return Model.Solo
            End Get
            Set(value As Boolean)
                If Model.Solo = value Then Return
                Model.Solo = value
                OnPropertyChanged()
                OnPropertyChanged(NameOf(Detail))
                _onChanged?.Invoke()
            End Set
        End Property

        Public Property MixGain As Double
            Get
                Return Model.MixGain
            End Get
            Set(value As Double)
                value = Math.Clamp(value, 0.0, 2.0)
                If Math.Abs(Model.MixGain - value) < 0.000000001 Then Return
                Model.MixGain = value
                OnPropertyChanged()
                OnPropertyChanged(NameOf(MixGainText))
                _onChanged?.Invoke()
            End Set
        End Property

        Public ReadOnly Property MixGainText As String
            Get
                Return Model.MixGain.ToString("0.##", CultureInfo.InvariantCulture)
            End Get
        End Property

        Public Property Pan As Double
            Get
                Return Model.Pan
            End Get
            Set(value As Double)
                value = Math.Clamp(value, -1.0, 1.0)
                If Math.Abs(Model.Pan - value) < 0.0001 Then Return
                Model.Pan = value
                OnPropertyChanged()
                OnPropertyChanged(NameOf(PanText))
                _onChanged?.Invoke()
            End Set
        End Property

        Public ReadOnly Property PanText As String
            Get
                Dim pct = CInt(Math.Round(Model.Pan * 100))
                If Math.Abs(pct) < 2 Then Return "C"
                Return If(pct < 0, $"L{-pct}", $"R{pct}")
            End Get
        End Property

        Public Property FormantShift As Double
            Get
                Return Model.FormantShift
            End Get
            Set(value As Double)
                value = Math.Clamp(value, -12.0, 12.0)
                If Math.Abs(Model.FormantShift - value) < 0.01 Then Return
                Model.FormantShift = value
                OnPropertyChanged()
                OnPropertyChanged(NameOf(FormantShiftText))
                _onChanged?.Invoke()
            End Set
        End Property

        Public ReadOnly Property FormantShiftText As String
            Get
                Return Model.FormantShift.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) & " st"
            End Get
        End Property

        Public Property Growl As Double
            Get
                Return Model.Growl
            End Get
            Set(value As Double)
                value = Math.Clamp(value, 0.0, 1.0)
                If Math.Abs(Model.Growl - value) < 0.005 Then Return
                Model.Growl = value
                OnPropertyChanged()
                OnPropertyChanged(NameOf(GrowlText))
                _onChanged?.Invoke()
            End Set
        End Property

        Public ReadOnly Property GrowlText As String
            Get
                Return $"{CInt(Math.Round(Model.Growl * 100))}%"
            End Get
        End Property

        Public ReadOnly Property Spatial As SpatialTrajectory
            Get
                Return Model.Spatial
            End Get
        End Property

        Public ReadOnly Property LyricName As String
            Get
                Return If(_resolveLyricName(Model.LyricId), LanguageService.Translate("未绑定歌词"))
            End Get
        End Property

        Public ReadOnly Property ParameterName As String
            Get
                Return If(_resolveParameterName(Model.ParameterSetId), LanguageService.Translate("未绑定参数"))
            End Get
        End Property

        Public ReadOnly Property VoicebankName As String
            Get
                Return If(String.IsNullOrWhiteSpace(Model.LibraryRoot),
                    LanguageService.Translate("未选择声库"),
                    Path.GetFileName(Model.LibraryRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)))
            End Get
        End Property

        Public ReadOnly Property Detail As String
            Get
                Return If(Enabled,
                    LanguageService.TranslateFormat("{0} · {1} · {2}", LyricName, ParameterName, VoicebankName),
                    LanguageService.TranslateFormat("已停用 · {0}", LyricName))
            End Get
        End Property

        Public Sub Refresh()
            OnPropertyChanged(NameOf(Name))
            OnPropertyChanged(NameOf(Enabled))
            OnPropertyChanged(NameOf(Muted))
            OnPropertyChanged(NameOf(Solo))
            OnPropertyChanged(NameOf(MixGain))
            OnPropertyChanged(NameOf(MixGainText))
            OnPropertyChanged(NameOf(Pan))
            OnPropertyChanged(NameOf(PanText))
            OnPropertyChanged(NameOf(FormantShift))
            OnPropertyChanged(NameOf(FormantShiftText))
            OnPropertyChanged(NameOf(Growl))
            OnPropertyChanged(NameOf(GrowlText))
            OnPropertyChanged(NameOf(Spatial))
            OnPropertyChanged(NameOf(LyricName))
            OnPropertyChanged(NameOf(ParameterName))
            OnPropertyChanged(NameOf(VoicebankName))
            OnPropertyChanged(NameOf(Detail))
        End Sub

        Public Overrides Function ToString() As String
            Return Model.Name
        End Function
    End Class

    ''' <summary>A row of the segment list belonging to the active lyric.</summary>
    Public NotInheritable Class SegmentRow
        Inherits ObservableObject

        Public Sub New(model As VoiceSegment, index As Integer)
            Me.Number = index + 1
            Me.Model = model
            Me.RangeText = $"{model.BeatStart:0.##} → {model.BeatEnd:0.##}"
            Me.PitchText = $"{model.SrcPitch} → {model.DstPitch}"
        End Sub

        Public ReadOnly Property Number As Integer
        Public ReadOnly Property Model As VoiceSegment
        Public ReadOnly Property RangeText As String
        Public ReadOnly Property PitchText As String

        Public Property Lyric As String
            Get
                Return Model.Lyric
            End Get
            Set(value As String)
                If Model.LyricOverride = value Then Return
                Model.LyricOverride = If(String.IsNullOrEmpty(value), Nothing, value)
                OnPropertyChanged()
            End Set
        End Property

        Public ReadOnly Property Vowel As String
            Get
                Return If(String.IsNullOrWhiteSpace(Model.Vowel), "—", Model.Vowel)
            End Get
        End Property

        Public ReadOnly Property FormantText As String
            Get
                Return If(Model.FormantHz IsNot Nothing AndAlso Model.FormantHz.Length = 7,
                    String.Join(" / ", Model.FormantHz.Select(Function(v) v.ToString("0"))),
                    LanguageService.Translate("声库实测"))
            End Get
        End Property

        Public Sub Refresh()
            OnPropertyChanged(NameOf(Lyric))
            OnPropertyChanged(NameOf(RangeText))
            OnPropertyChanged(NameOf(PitchText))
            OnPropertyChanged(NameOf(Vowel))
            OnPropertyChanged(NameOf(FormantText))
        End Sub

        Public Overrides Function ToString() As String
            Return $"{Number} {Lyric} {RangeText} {PitchText}"
        End Function
    End Class

    ''' <summary>One minimal voicebank unit below the piano roll, with vowel/formant summary.</summary>
    Public NotInheritable Class LyricUnitRow
        Inherits ObservableObject

        Public Sub New(model As LyricUnit)
            Me.Model = model
        End Sub

        Public ReadOnly Property Model As LyricUnit
        Public ReadOnly Property Id As String
            Get
                Return Model.Id
            End Get
        End Property
        Public ReadOnly Property Source As String
            Get
                Return Model.Text
            End Get
        End Property
        Public ReadOnly Property Display As String
            Get
                Return Model.Display
            End Get
        End Property
        Public ReadOnly Property Vowel As String
            Get
                Return If(String.IsNullOrWhiteSpace(Model.Vowel), "—", Model.Vowel)
            End Get
        End Property
        Public ReadOnly Property Length As Double
            Get
                Return Model.Length
            End Get
        End Property
        Public ReadOnly Property BeatStart As Double
            Get
                Return Model.BeatStart
            End Get
        End Property
        Public ReadOnly Property BeatEnd As Double
            Get
                Return Model.BeatEnd
            End Get
        End Property
        Public ReadOnly Property IsRest As Boolean
            Get
                Return Model.IsRest
            End Get
        End Property
        Public ReadOnly Property Caption As String
            Get
                Return If(IsRest,
                    LanguageService.TranslateFormat("{0}(休止)", Display),
                    LanguageService.TranslateFormat("{0}({1})", Display, Source))
            End Get
        End Property
        Public ReadOnly Property BeatText As String
            Get
                Return LanguageService.TranslateFormat("{0:0.##} → {1:0.##}（{2:0.##} 拍）", BeatStart, BeatEnd, Length)
            End Get
        End Property
        Public ReadOnly Property FormantText As String
            Get
                Return If(Model.FormantHz IsNot Nothing AndAlso Model.FormantHz.Length = 7,
                    String.Join(" / ", Model.FormantHz.Select(Function(v) v.ToString("0"))),
                    LanguageService.Translate("声库实测"))
            End Get
        End Property
        Public ReadOnly Property Detail As String
            Get
                Return If(IsRest,
                    LanguageService.TranslateFormat("歌词：{0}（休止） · {1}",
                        If(String.IsNullOrWhiteSpace(Model.Text), LanguageService.Translate("空格"), LanguageService.TranslateFormat("「{0}」", Model.Text)),
                        BeatText),
                    LanguageService.TranslateFormat("歌词「{0}」 · 音素 {1} · 元音 {2} · {3}", Source, Display, Vowel, BeatText))
            End Get
        End Property

        Public Sub Refresh()
            OnPropertyChanged(NameOf(Source))
            OnPropertyChanged(NameOf(Display))
            OnPropertyChanged(NameOf(Vowel))
            OnPropertyChanged(NameOf(Length))
            OnPropertyChanged(NameOf(BeatStart))
            OnPropertyChanged(NameOf(BeatEnd))
            OnPropertyChanged(NameOf(IsRest))
            OnPropertyChanged(NameOf(Caption))
            OnPropertyChanged(NameOf(BeatText))
            OnPropertyChanged(NameOf(FormantText))
            OnPropertyChanged(NameOf(Detail))
        End Sub

        Public Overrides Function ToString() As String
            Return $"{Caption} · {Vowel} · {BeatText}"
        End Function
    End Class

    ''' <summary>A row in the parameter-key navigator; shows whether the graph writes this key.</summary>
    Public NotInheritable Class ParameterKeyRow
        Inherits ObservableObject

        Private _hasOutput As Boolean

        Public Sub New(definition As ParameterKeys.Definition)
            Me.Definition = definition
        End Sub

        Public ReadOnly Property Definition As ParameterKeys.Definition
        Public ReadOnly Property Key As String
            Get
                Return Definition.Key
            End Get
        End Property
        Public ReadOnly Property Label As String
            Get
                Return NodeText.ParameterLabel(Definition.Key)
            End Get
        End Property
        Public ReadOnly Property Group As String
            Get
                If Definition.IsFormant Then
                    If Definition.Key.Contains(".BW", StringComparison.Ordinal) Then Return LanguageService.Translate("共振峰带宽")
                    If Definition.Key.Contains(".G", StringComparison.Ordinal) Then Return LanguageService.Translate("共振峰增益")
                    Return LanguageService.Translate("共振峰位置")
                End If
                If Definition.Key.StartsWith("followRatio", StringComparison.Ordinal) Then Return LanguageService.Translate("跟随")
                If Definition.Key.StartsWith("bandRatios", StringComparison.Ordinal) Then Return LanguageService.Translate("频带")
                Return LanguageService.Translate("合成参数")
            End Get
        End Property
        Public ReadOnly Property CountText As String
            Get
                Return If(_hasOutput, LanguageService.Translate("输出节点"), LanguageService.Translate("直通基础值"))
            End Get
        End Property

        Public Sub Refresh(hasOutput As Boolean)
            _hasOutput = hasOutput
            OnPropertyChanged(NameOf(CountText))
        End Sub

        Public Sub RefreshText()
            OnPropertyChanged(NameOf(Label))
            OnPropertyChanged(NameOf(Group))
            OnPropertyChanged(NameOf(CountText))
        End Sub

        Public Overrides Function ToString() As String
            Return Label
        End Function
    End Class

    ''' <summary>The inspector row for one graph node.</summary>
    Public NotInheritable Class NodeRow
        Inherits ObservableObject

        Private ReadOnly _graph As ParameterNodeGraph
        Private ReadOnly _changed As Action

        Public Sub New(model As ParameterNode, graph As ParameterNodeGraph, Optional onChanged As Action = Nothing)
            Me.Model = model
            _graph = graph
            _changed = onChanged
        End Sub

        Public ReadOnly Property Model As ParameterNode
        Public ReadOnly Property Id As String
            Get
                Return Model.Id
            End Get
        End Property

        Public Property Kind As NodeKind
            Get
                Return Model.Kind
            End Get
            Set(value As NodeKind)
                If Model.Kind = value Then Return
                Model.Kind = value
                Model.InputDefaults.Clear()
                Dim def = Model.ResolveDefinition()
                For Each sock As NodeSocket In def.Inputs
                    Model.InputDefaults.Add(sock.Default)
                Next
                _graph.Links.RemoveAll(Function(l) l.ToNode = Model.Id AndAlso l.ToSocket >= def.Inputs.Length)
                Touch(NameOf(Kind), NameOf(KindTitle), NameOf(Subtitle), NameOf(Preview), NameOf(InputDefaultsText))
            End Set
        End Property

        Public ReadOnly Property KindTitle As String
            Get
                Return NodeText.Title(Model)
            End Get
        End Property

        Public ReadOnly Property Subtitle As String
            Get
                Return NodeText.Subtitle(Model)
            End Get
        End Property

        Public Property Title As String
            Get
                Return Model.Label
            End Get
            Set(value As String)
                If Model.Label = value Then Return
                Model.Label = If(value, String.Empty)
                Touch(NameOf(Title), NameOf(Subtitle))
            End Set
        End Property

        Public Property Muted As Boolean
            Get
                Return Model.Muted
            End Get
            Set(value As Boolean)
                If Model.Muted = value Then Return
                Model.Muted = value
                Touch(NameOf(Muted))
            End Set
        End Property

        Public Property Value As Double
            Get
                Return Model.Value
            End Get
            Set(value As Double)
                If Math.Abs(Model.Value - value) < 0.000000000001 Then Return
                Model.Value = value
                Touch(NameOf(Value), NameOf(Subtitle), NameOf(Preview))
            End Set
        End Property

        Public Property ValueB As Double
            Get
                Return Model.ValueB
            End Get
            Set(value As Double)
                If Math.Abs(Model.ValueB - value) < 0.000000000001 Then Return
                Model.ValueB = value
                Touch(NameOf(ValueB), NameOf(Subtitle), NameOf(Preview))
            End Set
        End Property

        Public Property StartBeat As Double
            Get
                Return Model.StartBeat
            End Get
            Set(value As Double)
                If Math.Abs(Model.StartBeat - value) < 0.000000000001 Then Return
                Model.StartBeat = value
                Touch(NameOf(StartBeat), NameOf(Subtitle), NameOf(Preview))
            End Set
        End Property

        Public Property EndBeat As Double
            Get
                Return Model.EndBeat
            End Get
            Set(value As Double)
                If Math.Abs(Model.EndBeat - value) < 0.000000000001 Then Return
                Model.EndBeat = value
                Touch(NameOf(EndBeat), NameOf(Subtitle), NameOf(Preview))
            End Set
        End Property

        Public Property [Function] As String
            Get
                Return Model.Function
            End Get
            Set(value As String)
                If Model.Function = value Then Return
                Model.Function = value
                Touch(NameOf([Function]), NameOf(Subtitle))
            End Set
        End Property

        Public Property [Global] As String
            Get
                Return Model.Global
            End Get
            Set(value As String)
                If Model.Global = value Then Return
                Model.Global = value
                Touch(NameOf([Global]), NameOf(Subtitle))
            End Set
        End Property

        Public Property ParameterKey As String
            Get
                Return Model.Text
            End Get
            Set(value As String)
                If Model.Text = value Then Return
                Model.Text = If(value, String.Empty)
                Touch(NameOf(ParameterKey), NameOf(Subtitle))
            End Set
        End Property

        Public Property Vowel As String
            Get
                Return Model.Text
            End Get
            Set(value As String)
                If Model.Text = value Then Return
                Model.Text = If(value, String.Empty)
                Touch(NameOf(Vowel), NameOf(Subtitle))
            End Set
        End Property

        Public Property FormantIndex As Integer
            Get
                Return Model.FormantIndex
            End Get
            Set(value As Integer)
                value = Math.Clamp(value, 0, 6)
                If Model.FormantIndex = value Then Return
                Model.FormantIndex = value
                Touch(NameOf(FormantIndex), NameOf(Subtitle))
            End Set
        End Property

        Public Property Field As String
            Get
                Return Model.Field
            End Get
            Set(value As String)
                Dim fieldKey = VoicebankField.Get(value).Key
                If String.Equals(Model.Field, fieldKey, StringComparison.Ordinal) Then Return
                Model.Field = fieldKey
                Touch(NameOf(Field), NameOf(Subtitle))
            End Set
        End Property

        Public Property UseVoicebank As Boolean
            Get
                Return Model.UseVoicebank
            End Get
            Set(value As Boolean)
                If Model.UseVoicebank = value Then Return
                Model.UseVoicebank = value
                Touch(NameOf(UseVoicebank), NameOf(Subtitle))
            End Set
        End Property

        Public Property ManualValueText As String
            Get
                Return If(Double.IsFinite(Model.ManualValue), Model.ManualValue.ToString("0.###", CultureInfo.InvariantCulture), String.Empty)
            End Get
            Set(value As String)
                Dim textVal = If(value, String.Empty).Trim()
                Dim parsed As Double
                Dim manual = If(textVal.Length = 0, Double.NaN, If(Double.TryParse(textVal, NumberStyles.Float, CultureInfo.InvariantCulture, parsed), parsed, Double.NaN))
                If Double.IsNaN(manual) AndAlso Double.IsNaN(Model.ManualValue) Then Return
                If Math.Abs(manual - Model.ManualValue) < 0.000000000001 Then Return
                Model.ManualValue = manual
                Touch(NameOf(ManualValueText))
            End Set
        End Property

        Public Property BreathOutput As String
            Get
                Return Model.BreathOutput
            End Get
            Set(value As String)
                If Model.BreathOutput = value Then Return
                Model.BreathOutput = value
                Touch(NameOf(BreathOutput), NameOf(Subtitle))
            End Set
        End Property

        Public Property Amplitude As Double
            Get
                Return Model.Amplitude
            End Get
            Set(value As Double)
                If Math.Abs(Model.Amplitude - value) < 0.000000000001 Then Return
                Model.Amplitude = value
                Touch(NameOf(Amplitude), NameOf(Subtitle), NameOf(Preview))
            End Set
        End Property

        Public Property InputDefaultsText As String
            Get
                Dim sockets = Model.ResolveDefinition().Inputs
                Return String.Join(", ", sockets.Select(Function(s, i) Model.InputDefault(i).ToString("0.###", CultureInfo.InvariantCulture)))
            End Get
            Set(value As String)
                Dim sockets = Model.ResolveDefinition().Inputs
                If sockets.Length = 0 Then Return

                Dim parts = If(value, String.Empty).Split(","c, StringSplitOptions.RemoveEmptyEntries Or StringSplitOptions.TrimEntries)
                If parts.Length <> sockets.Length Then
                    Throw New FormatException(LanguageService.TranslateFormat("需要 {0} 个输入默认值（用逗号分隔）。", sockets.Length))
                End If

                Dim values = New Double(parts.Length - 1) {}
                For i As Integer = 0 To parts.Length - 1
                    Dim v As Double
                    If Not Double.TryParse(parts(i), NumberStyles.Float, CultureInfo.InvariantCulture, v) Then
                        Throw New FormatException(LanguageService.TranslateFormat("「{0}」不是数字。", parts(i)))
                    End If
                    values(i) = v
                Next

                For i As Integer = 0 To values.Length - 1
                    Model.SetInputDefault(i, values(i))
                Next
                OnPropertyChanged()
                _changed?.Invoke()
            End Set
        End Property

        Public Property CurveText As String
            Get
                Return String.Join(", ", Model.Curve.Points.Select(Function(p) $"{p.Beat:0.##}:{p.Value:0.###}"))
            End Get
            Set(value As String)
                Dim points = New List(Of ParameterCurvePoint)()
                For Each part In If(value, String.Empty).Split(","c, StringSplitOptions.RemoveEmptyEntries)
                    Dim pair = part.Split(":"c, StringSplitOptions.TrimEntries)
                    Dim beat As Double
                    Dim val As Double
                    If pair.Length <> 2 OrElse Not Double.TryParse(pair(0), NumberStyles.Float, CultureInfo.InvariantCulture, beat) OrElse Not Double.TryParse(pair(1), NumberStyles.Float, CultureInfo.InvariantCulture, val) Then
                        Throw New FormatException(LanguageService.TranslateFormat("曲线节点「{0}」应为 拍:值。", part.Trim()))
                    End If
                    points.Add(New ParameterCurvePoint With {.Beat = beat, .Value = val})
                Next
                Model.Curve.Points.Clear()
                Model.Curve.Points.AddRange(points.OrderBy(Function(p) p.Beat))
                Touch(NameOf(CurveText), NameOf(Subtitle), NameOf(Preview))
            End Set
        End Property

        Public ReadOnly Property Preview As IReadOnlyList(Of Double)
            Get
                Const samples As Integer = 33
                Select Case Model.Kind
                    Case NodeKind.TimeCurve
                        Dim pts = Model.Curve.Points
                        If pts.Count < 2 Then Return Array.Empty(Of Double)()
                        Dim fromB = pts(0).Beat
                        Dim toB = pts(pts.Count - 1).Beat
                        If Math.Abs(toB - fromB) < 0.000000001 Then Return Array.Empty(Of Double)()
                        Dim result = New Double(samples - 1) {}
                        For i As Integer = 0 To samples - 1
                            result(i) = Model.Curve.Evaluate(fromB + (toB - fromB) * i / (samples - 1))
                        Next
                        Return result

                    Case NodeKind.TimeGradient
                        Dim fromB = Model.StartBeat
                        Dim toB = Model.EndBeat
                        If Math.Abs(toB - fromB) < 0.000000001 Then Return Array.Empty(Of Double)()
                        Dim result = New Double(samples - 1) {}
                        For i As Integer = 0 To samples - 1
                            Dim t = CDbl(i) / (samples - 1)
                            t = t * t * (3 - 2 * t)
                            result(i) = Model.Value + (Model.ValueB - Model.Value) * t
                        Next
                        Return result

                    Case NodeKind.CurveRemap
                        If Model.Curve.Points.Count < 2 Then Return Array.Empty(Of Double)()
                        Dim result = New Double(samples - 1) {}
                        For i As Integer = 0 To samples - 1
                            result(i) = Model.Curve.Evaluate(CDbl(i) / (samples - 1))
                        Next
                        Return result

                    Case NodeKind.Noise, NodeKind.Random
                        Dim result = New Double(samples - 1) {}
                        For i As Integer = 0 To samples - 1
                            Dim t = 1 + i * 7.0 / (samples - 1)
                            Dim lattice = Math.Floor(t)
                            Dim fraction = t - lattice
                            Dim smooth = fraction * fraction * (3 - 2 * fraction)
                            result(i) = If(Model.Kind = NodeKind.Noise,
                                Math.Sin(lattice * 1.7 + Model.Amplitude) * Model.Amplitude * smooth,
                                Math.Sin(i * 2.3 + Model.Amplitude * 10) * Model.Amplitude)
                        Next
                        Return result

                    Case Else
                        Return Array.Empty(Of Double)()
                End Select
            End Get
        End Property

        Public Sub Refresh()
            OnPropertyChanged(NameOf(Kind))
            OnPropertyChanged(NameOf(KindTitle))
            OnPropertyChanged(NameOf(Subtitle))
            OnPropertyChanged(NameOf(Title))
            OnPropertyChanged(NameOf(Muted))
            OnPropertyChanged(NameOf(Value))
            OnPropertyChanged(NameOf(ValueB))
            OnPropertyChanged(NameOf(StartBeat))
            OnPropertyChanged(NameOf(EndBeat))
            OnPropertyChanged(NameOf([Function]))
            OnPropertyChanged(NameOf([Global]))
            OnPropertyChanged(NameOf(ParameterKey))
            OnPropertyChanged(NameOf(Vowel))
            OnPropertyChanged(NameOf(FormantIndex))
            OnPropertyChanged(NameOf(Field))
            OnPropertyChanged(NameOf(UseVoicebank))
            OnPropertyChanged(NameOf(ManualValueText))
            OnPropertyChanged(NameOf(BreathOutput))
            OnPropertyChanged(NameOf(Amplitude))
            OnPropertyChanged(NameOf(InputDefaultsText))
            OnPropertyChanged(NameOf(CurveText))
            OnPropertyChanged(NameOf(Preview))
        End Sub

        Private Sub Touch(ParamArray properties As String())
            For Each prop In properties
                OnPropertyChanged(prop)
            Next
            _changed?.Invoke()
        End Sub
    End Class

    ''' <summary>A row of the user dictionary list.</summary>
    Public NotInheritable Class DictionaryEntryRow
        Inherits ObservableObject

        Public Sub New(model As DictionaryEntry)
            Me.Model = model
            Me.Text = model.Text
        End Sub

        Public ReadOnly Property Text As String
        Public ReadOnly Property Model As DictionaryEntry

        Public ReadOnly Property Detail As String
            Get
                Return LanguageService.TranslateFormat("{0} 音 · {1}", Model.Parts.Count,
                    String.Join(" + ", Model.Parts.Select(Function(p) Path.GetFileNameWithoutExtension(p.Audio))))
            End Get
        End Property

        Public Sub Refresh()
            OnPropertyChanged(NameOf(Detail))
        End Sub
    End Class

    Public NotInheritable Class LogEntry
        Public Sub New(time As DateTime, kind As String, message As String)
            Me.Time = time
            Me.Kind = kind
            Me.Message = message
        End Sub

        Public ReadOnly Property Time As DateTime
        Public ReadOnly Property Kind As String
        Public ReadOnly Property Message As String

        Public ReadOnly Property TimeText As String
            Get
                Return Time.ToString("HH:mm:ss")
            End Get
        End Property

        Public ReadOnly Property IsWarning As Boolean
            Get
                Return Kind = "warn" OrElse Kind = "error"
            End Get
        End Property
    End Class

    Public NotInheritable Class LanguageRow
        Public Sub New(pack As LanguagePack)
            Me.Pack = pack
        End Sub

        Public ReadOnly Property Pack As LanguagePack
        Public ReadOnly Property Code As String
            Get
                Return Pack.Code
            End Get
        End Property
        Public ReadOnly Property Name As String
            Get
                Return Pack.Name
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return Name
        End Function
    End Class

    Public NotInheritable Class VoicebankOption
        Public Sub New(name As String, path As String)
            Me.Name = name
            Me.Path = path
        End Sub

        Public ReadOnly Property Name As String
        Public ReadOnly Property Path As String

        Public Overrides Function ToString() As String
            Return Name
        End Function
    End Class

    Public NotInheritable Class VoicebankFieldRow
        Inherits ObservableObject

        Public Sub New(field As VoicebankField)
            Me.Field = field
        End Sub

        Public ReadOnly Property Field As VoicebankField
        Public ReadOnly Property Key As String
            Get
                Return Field.Key
            End Get
        End Property
        Public ReadOnly Property Label As String
            Get
                Return NodeText.Field(Field)
            End Get
        End Property

        Public Sub Refresh()
            OnPropertyChanged(NameOf(Label))
        End Sub

        Public Overrides Function ToString() As String
            Return Label
        End Function
    End Class

    Public NotInheritable Class ParameterRow
        Inherits ObservableObject

        Private _value As Double
        Private ReadOnly _apply As Action(Of Double)

        Public Sub New(label As String, minimum As Double, maximum As Double, [step] As Double, value As Double, apply As Action(Of Double))
            Me.Label = label
            Me.Minimum = minimum
            Me.Maximum = maximum
            Me.Step = [step]
            _value = value
            _apply = apply
        End Sub

        Public ReadOnly Property Label As String
        Public ReadOnly Property Minimum As Double
        Public ReadOnly Property Maximum As Double
        Public ReadOnly Property [Step] As Double
        Public ReadOnly Property LargeStep As Double
            Get
                Return [Step] * 10
            End Get
        End Property
        Public ReadOnly Property ValueText As String
            Get
                Return _value.ToString("0.##", CultureInfo.InvariantCulture)
            End Get
        End Property

        Public Property Value As Double
            Get
                Return _value
            End Get
            Set(value As Double)
                If Not SetProperty(_value, value) Then Return
                OnPropertyChanged(NameOf(ValueText))
                _apply(value)
            End Set
        End Property
    End Class

    ' ------------------------------------------------------------------
    ' Plugin UI Row Models
    ' ------------------------------------------------------------------
    Public NotInheritable Class PluginRow
        Inherits ObservableObject

        Private ReadOnly _toggleEnabled As Action(Of String, Boolean)

        Public Sub New(entry As LoadedPluginEntry, toggleEnabled As Action(Of String, Boolean))
            Me.Entry = entry
            _toggleEnabled = toggleEnabled
        End Sub

        Public ReadOnly Property Entry As LoadedPluginEntry
        Public ReadOnly Property Id As String
            Get
                Return Entry.Manifest.Id
            End Get
        End Property
        Public ReadOnly Property Name As String
            Get
                Return Entry.Manifest.Name
            End Get
        End Property
        Public ReadOnly Property Version As String
            Get
                Return Entry.Manifest.Version
            End Get
        End Property
        Public ReadOnly Property Author As String
            Get
                Return If(String.IsNullOrWhiteSpace(Entry.Manifest.Author), "未知作者", Entry.Manifest.Author)
            End Get
        End Property
        Public ReadOnly Property OriginText As String
            Get
                Return LanguageService.Translate(If(Entry.Origin = PluginOrigin.Official, "官方", "民间"))
            End Get
        End Property
        Public ReadOnly Property StatusText As String
            Get
                If Not Entry.Enabled Then Return LanguageService.Translate("已禁用")
                If Entry.IsLoaded Then Return LanguageService.Translate("已加载")
                Return If(String.IsNullOrWhiteSpace(Entry.ErrorMessage), LanguageService.Translate("未加载"), LanguageService.TranslateFormat("错误：{0}", Entry.ErrorMessage))
            End Get
        End Property
        Public ReadOnly Property Capabilities As String
            Get
                Return Entry.CapabilitiesSummary
            End Get
        End Property
        Public ReadOnly Property Description As String
            Get
                Return Entry.Manifest.Description
            End Get
        End Property
        Public ReadOnly Property FolderPath As String
            Get
                Return Entry.FolderPath
            End Get
        End Property

        Public Property Enabled As Boolean
            Get
                Return Entry.Enabled
            End Get
            Set(value As Boolean)
                If Entry.Enabled = value Then Return
                _toggleEnabled?.Invoke(Entry.Manifest.Id, value)
            End Set
        End Property
    End Class

    Public NotInheritable Class InstrumentTrackRow
        Inherits ObservableObject

        Private ReadOnly _onChanged As Action

        Public Sub New(model As InstrumentTrackDocument, pluginAvailable As Boolean, Optional onChanged As Action = Nothing)
            Me.Model = model
            Me.PluginAvailable = pluginAvailable
            _onChanged = onChanged
        End Sub

        Public ReadOnly Property Model As InstrumentTrackDocument
        Public ReadOnly Property PluginAvailable As Boolean
        Public ReadOnly Property Id As String
            Get
                Return Model.Id
            End Get
        End Property

        Public Property Name As String
            Get
                Return Model.Name
            End Get
            Set(value As String)
                If Model.Name = value Then Return
                Model.Name = value
                OnPropertyChanged()
                _onChanged?.Invoke()
            End Set
        End Property

        Public Property Enabled As Boolean
            Get
                Return Model.Enabled
            End Get
            Set(value As Boolean)
                If Model.Enabled = value Then Return
                Model.Enabled = value
                OnPropertyChanged()
                OnPropertyChanged(NameOf(Detail))
                _onChanged?.Invoke()
            End Set
        End Property

        Public Property MixGain As Double
            Get
                Return Model.MixGain
            End Get
            Set(value As Double)
                value = Math.Clamp(value, 0.0, 2.5)
                If Math.Abs(Model.MixGain - value) < 0.000000001 Then Return
                Model.MixGain = value
                OnPropertyChanged()
                OnPropertyChanged(NameOf(Detail))
                _onChanged?.Invoke()
            End Set
        End Property

        Public Property Pan As Double
            Get
                Return Model.Pan
            End Get
            Set(value As Double)
                value = Math.Clamp(value, -1.0, 1.0)
                If Math.Abs(Model.Pan - value) < 0.000000001 Then Return
                Model.Pan = value
                OnPropertyChanged()
                _onChanged?.Invoke()
            End Set
        End Property

        Public ReadOnly Property Detail As String
            Get
                Dim status = If(PluginAvailable, Model.InstrumentId, LanguageService.TranslateFormat("缺失插件：{0}", Model.PluginId))
                Return LanguageService.TranslateFormat("{0} · {1} 音符 · 增益 {2:0.##}", status, Model.Notes.Count, Model.MixGain)
            End Get
        End Property

        Public Sub Refresh()
            OnPropertyChanged(NameOf(Name))
            OnPropertyChanged(NameOf(Enabled))
            OnPropertyChanged(NameOf(MixGain))
            OnPropertyChanged(NameOf(Pan))
            OnPropertyChanged(NameOf(Detail))
        End Sub

        Public Overrides Function ToString() As String
            Return Name
        End Function
    End Class

    Public NotInheritable Class EffectSlotRow
        Inherits ObservableObject

        Private ReadOnly _onChanged As Action

        Public Sub New(model As AudioEffectSlot, pluginAvailable As Boolean, Optional onChanged As Action = Nothing)
            Me.Model = model
            Me.PluginAvailable = pluginAvailable
            _onChanged = onChanged
        End Sub

        Public ReadOnly Property Model As AudioEffectSlot
        Public ReadOnly Property PluginAvailable As Boolean
        Public ReadOnly Property DisplayName As String
            Get
                Return If(String.IsNullOrWhiteSpace(Model.DisplayName), Model.EffectId, Model.DisplayName)
            End Get
        End Property
        Public ReadOnly Property StatusText As String
            Get
                Return If(PluginAvailable, LanguageService.Translate(If(Model.Enabled, "启用", "旁通")), LanguageService.TranslateFormat("缺失插件 ({0})", Model.PluginId))
            End Get
        End Property

        Public Sub Refresh()
            OnPropertyChanged(NameOf(DisplayName))
            OnPropertyChanged(NameOf(StatusText))
        End Sub

        Public Property Enabled As Boolean
            Get
                Return Model.Enabled
            End Get
            Set(value As Boolean)
                If Model.Enabled = value Then Return
                Model.Enabled = value
                OnPropertyChanged()
                OnPropertyChanged(NameOf(StatusText))
                _onChanged?.Invoke()
            End Set
        End Property

        Public Overrides Function ToString() As String
            Return $"{DisplayName} [{StatusText}]"
        End Function
    End Class

    Public NotInheritable Class WorkspaceViewTabRow
        Public Sub New(item As LoadedWorkspaceViewItem, content As FrameworkElement)
            Me.Item = item
            Me.Content = content
        End Sub

        Public ReadOnly Property Item As LoadedWorkspaceViewItem
        Public ReadOnly Property Content As FrameworkElement
        Public ReadOnly Property Title As String
            Get
                Return Item.Descriptor.Title
            End Get
        End Property
        Public ReadOnly Property Description As String
            Get
                Return $"{Item.PluginName} · {Item.Descriptor.Description}"
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return Title
        End Function
    End Class

    Public NotInheritable Class PluginNodeChoiceRow
        Public Sub New(item As LoadedPluginNodeItem)
            Me.Item = item
        End Sub

        Public ReadOnly Property Item As LoadedPluginNodeItem
        Public ReadOnly Property Label As String
            Get
                Return $"{Item.Descriptor.Title} ({Item.PluginName})"
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return Label
        End Function
    End Class

    Public NotInheritable Class InstrumentDescriptorRow
        Public Sub New(item As LoadedInstrumentItem)
            Me.Item = item
        End Sub

        Public ReadOnly Property Item As LoadedInstrumentItem
        Public ReadOnly Property Label As String
            Get
                Return $"{Item.Descriptor.Name} ({Item.PluginName})"
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return Label
        End Function
    End Class

    Public NotInheritable Class EffectDescriptorRow
        Public Sub New(item As LoadedEffectItem)
            Me.Item = item
        End Sub

        Public ReadOnly Property Item As LoadedEffectItem
        Public ReadOnly Property Label As String
            Get
                Return $"{Item.Descriptor.Name} ({Item.PluginName})"
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return Label
        End Function
    End Class

    Public NotInheritable Class EngineBackendItem
        Inherits ObservableObject

        Private ReadOnly _rawName As String

        Public Sub New(backend As VocalB1.Core.Configuration.EngineBackend, name As String)
            Me.Backend = backend
            _rawName = name
        End Sub

        Public ReadOnly Property Backend As VocalB1.Core.Configuration.EngineBackend
        Public ReadOnly Property Name As String
            Get
                Return LanguageService.Translate(_rawName)
            End Get
        End Property

        Public Sub Refresh()
            OnPropertyChanged(NameOf(Name))
        End Sub

        Public Overrides Function ToString() As String
            Return Name
        End Function
    End Class

End Namespace
