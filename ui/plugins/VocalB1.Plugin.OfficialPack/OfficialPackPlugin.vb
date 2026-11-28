Imports System.IO
Imports System.Text.Json
Imports System.Windows
Imports System.Windows.Controls
Imports System.Windows.Media
Imports VocalB1.Core.Models
Imports VocalB1.Core.Pitch
Imports VocalB1.PluginSdk

''' <summary>
''' Official sample plugin pack written in VB.NET demonstrating all VocalB1 plugin capabilities:
''' score processing, custom parameter node, audio effect, virtual instrument, WPF tool window,
''' embedded workspace view ("其他 UI"), and project/note import-export.
''' </summary>
Public NotInheritable Class OfficialPackPlugin
    Implements IVocalPlugin
    Implements IScoreProcessorPlugin
    Implements INodePlugin
    Implements IAudioEffectPlugin
    Implements IInstrumentPlugin
    Implements IUiExtensionPlugin
    Implements IWorkspaceViewPlugin
    Implements IProjectExporterPlugin
    Implements IProjectImporterPlugin

    Private _host As IPluginHostContext

    Public ReadOnly Property Id As String Implements IVocalPlugin.Id
        Get
            Return "vocalb1.official.pack"
        End Get
    End Property

    Public ReadOnly Property Name As String Implements IVocalPlugin.Name
        Get
            Return "VocalB1 官方扩展工具包 (VB.NET)"
        End Get
    End Property

    Public ReadOnly Property Version As String Implements IVocalPlugin.Version
        Get
            Return "1.0.0"
        End Get
    End Property

    Public ReadOnly Property Author As String Implements IVocalPlugin.Author
        Get
            Return "VocalB1 Official"
        End Get
    End Property

    Public ReadOnly Property Description As String Implements IVocalPlugin.Description
        Get
            Return "包含音高移调/节拍对齐、颤音 LFO 节点、立体声延迟、基础电钢乐器、统计工具窗与混音扩展视图。"
        End Get
    End Property

    Public ReadOnly Property Origin As PluginOrigin Implements IVocalPlugin.Origin
        Get
            Return PluginOrigin.Official
        End Get
    End Property

    Public Sub Initialize(host As IPluginHostContext) Implements IVocalPlugin.Initialize
        _host = host
        _host?.Log("info", "OfficialPackPlugin (VB.NET) 已初始化。")
    End Sub

    Public Sub Shutdown() Implements IVocalPlugin.Shutdown
        _host = Nothing
    End Sub

    ' ------------------------------------------------------------------
    ' 1. Score processing
    ' ------------------------------------------------------------------
    Public Function GetScoreActions() As IReadOnlyList(Of ScoreActionDescriptor) Implements IScoreProcessorPlugin.GetScoreActions
        Return New List(Of ScoreActionDescriptor) From {
            New ScoreActionDescriptor With {
                .Id = "transpose_up",
                .Title = "当前歌词音符 +1 半音",
                .Category = "官方乐谱工具",
                .Description = "将当前选中歌手/歌词的所有音符上移一个半音。"
            },
            New ScoreActionDescriptor With {
                .Id = "transpose_down",
                .Title = "当前歌词音符 -1 半音",
                .Category = "官方乐谱工具",
                .Description = "将当前选中歌手/歌词的所有音符下移一个半音。"
            },
            New ScoreActionDescriptor With {
                .Id = "quantize_quarter",
                .Title = "音符对齐到 1/4 拍网格",
                .Category = "官方乐谱工具",
                .Description = "将当前歌词中的起止拍位对齐到 0.25 拍。"
            },
            New ScoreActionDescriptor With {
                .Id = "style_portamento_vibrato",
                .Title = "唱腔预设：自然滑音 + 尾音颤音",
                .Category = "零体积唱腔预设",
                .Description = "为长音自动绘制字头微滑音与尾音正弦颤音 PIT 曲线。"
            },
            New ScoreActionDescriptor With {
                .Id = "style_autotune",
                .Title = "唱腔预设：硬切电音 (Auto-Tune)",
                .Category = "零体积唱腔预设",
                .Description = "清除过渡滑音并将 PIT 线对齐到硬阶梯音高。"
            },
            New ScoreActionDescriptor With {
                .Id = "style_breathy_ballad",
                .Title = "唱腔预设：抒情气声",
                .Category = "零体积唱腔预设",
                .Description = "适度提升气声并延长音符过渡时间，呈现柔和抒情唱腔。"
            },
            New ScoreActionDescriptor With {
                .Id = "style_energetic_pop",
                .Title = "唱腔预设：元气强起音",
                .Category = "零体积唱腔预设",
                .Description = "收紧气声与起音过渡，并在字头加入轻微上扬冲击。"
            }
        }
    End Function

    Public Sub ExecuteScoreAction(actionId As String, host As IPluginHostContext) Implements IScoreProcessorPlugin.ExecuteScoreAction
        If host Is Nothing Then Return
        Dim targetLyric = host.SelectedLyric
        If targetLyric Is Nothing Then
            host.Log("warn", "没有选中的歌词数据块，无法执行乐谱插件动作。")
            Return
        End If

        Dim targetLyricId = targetLyric.Id
        Select Case actionId
            Case "transpose_up"
                TransposeLyric(host, targetLyricId, 1)
            Case "transpose_down"
                TransposeLyric(host, targetLyricId, -1)
            Case "quantize_quarter"
                QuantizeLyric(host, targetLyricId, 0.25)
            Case "style_portamento_vibrato"
                ApplyVocalStyle(host, targetLyricId, "portamento_vibrato", "自然滑音 + 尾音颤音")
            Case "style_autotune"
                ApplyVocalStyle(host, targetLyricId, "autotune", "硬切电音 (Auto-Tune)")
            Case "style_breathy_ballad"
                ApplyVocalStyle(host, targetLyricId, "breathy_ballad", "抒情气声")
            Case "style_energetic_pop"
                ApplyVocalStyle(host, targetLyricId, "energetic_pop", "元气强起音")
        End Select
    End Sub

    Private Shared Sub ApplyVocalStyle(host As IPluginHostContext, lyricId As String, styleKey As String, title As String)
        host.CommitProjectEdit($"官方唱腔预设：{title}", Sub(project)
                                                      Dim lyric = project.FindLyric(lyricId)
                                                      If lyric Is Nothing OrElse lyric.Segments.Count = 0 Then Return
                                                      Dim sorted = lyric.Segments.OrderBy(Function(s) s.BeatStart).ToList()
                                                      Dim maxBeat = Math.Max(2.0, sorted.Max(Function(s) s.BeatEnd) + 1.0)
                                                      lyric.PitchRaster.EnsureSize(lyric.PitchRaster.IndexOfBeat(maxBeat) + 1)

                                                      For i = 0 To sorted.Count - 1
                                                          Dim seg = sorted(i)
                                                          Dim dur = seg.BeatEnd - seg.BeatStart
                                                          Dim dstSemi As Double = 0
                                                          PitchMath.TryParseSemitones(seg.DstPitch, dstSemi)

                                                          Select Case styleKey
                                                              Case "portamento_vibrato"
                                                                  seg.Transition = Math.Min(0.22, dur * 0.25)
                                                                  Dim i0 = lyric.PitchRaster.IndexOfBeat(seg.BeatStart)
                                                                  Dim i1 = lyric.PitchRaster.IndexOfBeat(seg.BeatEnd)
                                                                  Dim prevSemi = dstSemi
                                                                  If i > 0 Then PitchMath.TryParseSemitones(sorted(i - 1).DstPitch, prevSemi)
                                                                  Dim portLen = Math.Max(1, Math.Min((i1 - i0) \ 3, 20))
                                                                  For idx = i0 To i1
                                                                      Dim rel = idx - i0
                                                                      Dim semi = dstSemi
                                                                      If rel < portLen Then
                                                                          Dim t = rel / CDbl(portLen)
                                                                          semi = prevSemi + (dstSemi - prevSemi) * (t * t * (3 - 2 * t))
                                                                      ElseIf dur >= 1.25 AndAlso rel > (i1 - i0) \ 2 Then
                                                                          Dim vibPhase = (lyric.PitchRaster.BeatOfIndex(idx) - seg.BeatStart) * 5.2 * Math.PI * 2.0
                                                                          semi += 0.35 * Math.Sin(vibPhase)
                                                                      End If
                                                                      lyric.PitchRaster.SetValue(idx, semi)
                                                                  Next
                                                              Case "autotune"
                                                                  seg.Transition = 0.0
                                                                  seg.BreathyThr = 0.45
                                                                  lyric.PitchRaster.Paint(seg.BeatStart, seg.BeatEnd, dstSemi)
                                                              Case "breathy_ballad"
                                                                  seg.Transition = Math.Min(0.32, dur * 0.35)
                                                                  seg.BreathyThr = 1.65
                                                              Case "energetic_pop"
                                                                  seg.Transition = Math.Min(0.08, dur * 0.12)
                                                                  seg.BreathyThr = 0.70
                                                                  Dim i0 = lyric.PitchRaster.IndexOfBeat(seg.BeatStart)
                                                                  Dim iEndHead = Math.Min(lyric.PitchRaster.IndexOfBeat(seg.BeatEnd), i0 + 10)
                                                                  For idx = i0 To iEndHead
                                                                      Dim t = (idx - i0) / CDbl(Math.Max(1, iEndHead - i0))
                                                                      lyric.PitchRaster.SetValue(idx, dstSemi - 0.65 * (1.0 - t))
                                                                  Next
                                                          End Select
                                                      Next
                                                  End Sub)
    End Sub

    Private Shared Sub TransposeLyric(host As IPluginHostContext, lyricId As String, deltaSemitones As Integer)
        host.CommitProjectEdit($"官方插件：移调 {deltaSemitones:+#;-#;0} 半音", Sub(project)
                                                                      Dim lyric = project.FindLyric(lyricId)
                                                                      If lyric Is Nothing Then Return
                                                                      For Each seg In lyric.Segments
                                                                          Dim semi As Double
                                                                          If PitchMath.TryParseSemitones(seg.DstPitch, semi) Then
                                                                              seg.DstPitch = PitchMath.ToPitchName(semi + deltaSemitones)
                                                                          End If
                                                                      Next
                                                                      If lyric.PitchRaster IsNot Nothing AndAlso lyric.PitchRaster.HasValues Then
                                                                          lyric.PitchRaster.ShiftRange(1.0, Math.Max(1.0, lyric.TotalBeats + 1.0), 0.0, deltaSemitones)
                                                                      End If
                                                                  End Sub)
    End Sub

    Private Shared Sub QuantizeLyric(host As IPluginHostContext, lyricId As String, gridBeats As Double)
        host.CommitProjectEdit("官方插件：音符对齐 1/4 拍", Sub(project)
                                                            Dim lyric = project.FindLyric(lyricId)
                                                            If lyric Is Nothing Then Return
                                                            Dim unitBySeg = lyric.Phrase.AllUnits _
                                                                .Where(Function(u) Not String.IsNullOrWhiteSpace(u.SegmentId)) _
                                                                .ToDictionary(Function(u) u.SegmentId, StringComparer.Ordinal)
                                                            For Each seg In lyric.Segments
                                                                Dim qStart = Math.Max(1.0, Math.Round(seg.BeatStart / gridBeats) * gridBeats)
                                                                Dim qEnd = Math.Max(qStart + gridBeats, Math.Round(seg.BeatEnd / gridBeats) * gridBeats)
                                                                seg.BeatStart = qStart
                                                                seg.BeatEnd = qEnd
                                                                Dim linkedUnit As LyricUnit = Nothing
                                                                If unitBySeg.TryGetValue(seg.Id, linkedUnit) Then
                                                                    linkedUnit.BeatStart = qStart
                                                                    linkedUnit.Length = qEnd - qStart
                                                                End If
                                                            Next
                                                            SegmentLayout.RemoveOverlaps(lyric)
                                                        End Sub)
    End Sub

    ' ------------------------------------------------------------------
    ' 2. Custom parameter node
    ' ------------------------------------------------------------------
    Public Function GetNodes() As IReadOnlyList(Of PluginNodeDescriptor) Implements INodePlugin.GetNodes
        Return New List(Of PluginNodeDescriptor) From {
            New PluginNodeDescriptor With {
                .NodeTypeId = "official.vibrato_lfo",
                .Title = "正弦颤音 LFO",
                .Category = "官方插件",
                .Color = "#3B6E8C",
                .Inputs = New NodeSocket() {
                    New NodeSocket("频率 (Hz)", 5.5),
                    New NodeSocket("深度", 15.0),
                    New NodeSocket("起振拍", 1.0)
                },
                .Outputs = New NodeSocket() {
                    New NodeSocket("偏移")
                }
            }
        }
    End Function

    Public Function EvaluateNode(nodeTypeId As String, outputSocket As Integer, globals As FrameGlobals, inputs As Double(), configJson As String) As Double Implements INodePlugin.EvaluateNode
        If String.Equals(nodeTypeId, "official.vibrato_lfo", StringComparison.OrdinalIgnoreCase) Then
            Dim freqHz = If(inputs IsNot Nothing AndAlso inputs.Length > 0, inputs(0), 5.5)
            Dim depth = If(inputs IsNot Nothing AndAlso inputs.Length > 1, inputs(1), 15.0)
            Dim onsetBeat = If(inputs IsNot Nothing AndAlso inputs.Length > 2, inputs(2), 1.0)
            If globals.Beat < onsetBeat Then Return 0.0
            Dim ramp = Math.Min(1.0, Math.Max(0.0, (globals.Beat - onsetBeat) / 0.5))
            Return Math.Sin(2.0 * Math.PI * freqHz * globals.TimeSeconds) * depth * ramp
        End If
        Return 0.0
    End Function

    ' ------------------------------------------------------------------
    ' 3. Audio post-processing effect
    ' ------------------------------------------------------------------
    Private NotInheritable Class DelayConfig
        Public Property DelayMs As Double = 180.0
        Public Property Feedback As Double = 0.25
        Public Property Mix As Double = 0.2
        Public Property Gain As Double = 1.0
    End Class

    Public Function GetEffects() As IReadOnlyList(Of AudioEffectDescriptor) Implements IAudioEffectPlugin.GetEffects
        Return New List(Of AudioEffectDescriptor) From {
            New AudioEffectDescriptor With {
                .Id = "official.stereo_delay",
                .Name = "官方立体声延迟与增益",
                .Description = "在渲染音频后叠加轻度乒乓延迟与输出电平调整。",
                .DefaultConfigJson = "{""delayMs"":180,""feedback"":0.25,""mix"":0.2,""gain"":1.0}"
            }
        }
    End Function

    Public Sub ProcessAudio(effectId As String, left As Double(), right As Double(), sampleRate As Integer, configJson As String) Implements IAudioEffectPlugin.ProcessAudio
        If left Is Nothing OrElse right Is Nothing OrElse sampleRate <= 0 Then Return
        Dim cfg = ParseDelayConfig(configJson)
        Dim count = Math.Min(left.Length, right.Length)
        If count = 0 Then Return

        Dim delaySamples = Math.Max(1, CInt(Math.Round(Math.Clamp(cfg.DelayMs, 10.0, 1500.0) * sampleRate / 1000.0)))
        Dim feedback = Math.Clamp(cfg.Feedback, 0.0, 0.85)
        Dim wet = Math.Clamp(cfg.Mix, 0.0, 1.0)
        Dim dry = 1.0 - wet * 0.5
        Dim gain = Math.Clamp(cfg.Gain, 0.0, 2.5)

        Dim bufL = New Double(delaySamples - 1) {}
        Dim bufR = New Double(delaySamples - 1) {}
        Dim idx = 0

        For i As Integer = 0 To count - 1
            Dim inL = left(i)
            Dim inR = right(i)
            Dim dL = bufL(idx)
            Dim dR = bufR(idx)

            bufL(idx) = inL + dR * feedback
            bufR(idx) = inR + dL * feedback
            idx += 1
            If idx >= delaySamples Then idx = 0

            left(i) = Math.Clamp((inL * dry + dL * wet) * gain, -1.0, 1.0)
            right(i) = Math.Clamp((inR * dry + dR * wet) * gain, -1.0, 1.0)
        Next
    End Sub

    Public Function CreateEffectEditor(effectId As String, configJson As String, onConfigChanged As Action(Of String)) As FrameworkElement Implements IAudioEffectPlugin.CreateEffectEditor
        Dim cfg = ParseDelayConfig(configJson)
        Dim panel = New StackPanel With {.Margin = New Thickness(4)}
        panel.Children.Add(New TextBlock With {
            .Text = "官方立体声延迟参数 (VB.NET UI)",
            .FontWeight = FontWeights.SemiBold,
            .Margin = New Thickness(0, 0, 0, 6)
        })

        Dim mixBox = AddLabeledNumberRow(panel, "干湿比 (0~1):", cfg.Mix.ToString("0.##"))
        Dim delayBox = AddLabeledNumberRow(panel, "延迟 (ms):", cfg.DelayMs.ToString("0"))
        Dim gainBox = AddLabeledNumberRow(panel, "输出增益:", cfg.Gain.ToString("0.##"))

        Dim applyBtn = New Button With {.Content = "应用效果参数", .Margin = New Thickness(0, 6, 0, 0)}
        AddHandler applyBtn.Click, Sub()
                                       Dim val As Double
                                       If Double.TryParse(mixBox.Text, val) Then cfg.Mix = Math.Clamp(val, 0.0, 1.0)
                                       If Double.TryParse(delayBox.Text, val) Then cfg.DelayMs = Math.Clamp(val, 10.0, 1500.0)
                                       If Double.TryParse(gainBox.Text, val) Then cfg.Gain = Math.Clamp(val, 0.0, 2.5)
                                       onConfigChanged?.Invoke(JsonSerializer.Serialize(cfg))
                                   End Sub
        panel.Children.Add(applyBtn)
        Return panel
    End Function

    ' ------------------------------------------------------------------
    ' 4. Virtual instrument ("其他乐器")
    ' ------------------------------------------------------------------
    Private NotInheritable Class PianoConfig
        Public Property Brightness As Double = 0.35
        Public Property ReleaseSeconds As Double = 0.25
    End Class

    Public Function GetInstruments() As IReadOnlyList(Of InstrumentDescriptor) Implements IInstrumentPlugin.GetInstruments
        Return New List(Of InstrumentDescriptor) From {
            New InstrumentDescriptor With {
                .Id = "official.electric_piano",
                .Name = "官方基础电钢 (VB.NET)",
                .Description = "零外部依赖的泛音电钢合成器，将音符离线渲染为立体声与歌声混音。",
                .DefaultConfigJson = "{""brightness"":0.35,""releaseSeconds"":0.25}"
            }
        }
    End Function

    Public Function RenderNotes(
        instrumentId As String,
        notes As IReadOnlyList(Of InstrumentNote),
        bpm As Double,
        sampleRate As Integer,
        totalDurationSeconds As Double,
        configJson As String) As InstrumentRenderResult Implements IInstrumentPlugin.RenderNotes

        Dim sr = If(sampleRate > 0, sampleRate, 44100)
        Dim safeBpm = Math.Max(20.0, bpm)
        Dim secPerBeat = 60.0 / safeBpm
        Dim cfg = ParsePianoConfig(configJson)
        Dim relSec = Math.Clamp(cfg.ReleaseSeconds, 0.02, 2.0)
        Dim brightness = Math.Clamp(cfg.Brightness, 0.0, 1.0)

        Dim maxNoteEndSec = 0.0
        If notes IsNot Nothing Then
            For Each n In notes
                Dim endSec = Math.Max(0.0, (n.BeatEnd - 1.0) * secPerBeat) + relSec
                If endSec > maxNoteEndSec Then maxNoteEndSec = endSec
            Next
        End If

        Dim duration = Math.Max(totalDurationSeconds, maxNoteEndSec)
        Dim totalSamples = Math.Max(1, CInt(Math.Ceiling(duration * sr)))
        Dim left = New Double(totalSamples - 1) {}
        Dim right = New Double(totalSamples - 1) {}

        If notes IsNot Nothing Then
            For Each n In notes
                Dim startSec = Math.Max(0.0, (n.BeatStart - 1.0) * secPerBeat)
                Dim endSec = Math.Max(startSec + 0.05, (n.BeatEnd - 1.0) * secPerBeat)
                Dim startIdx = Math.Clamp(CInt(Math.Floor(startSec * sr)), 0, totalSamples - 1)
                Dim noteEndIdx = Math.Clamp(CInt(Math.Ceiling(endSec * sr)), startIdx + 1, totalSamples)
                Dim releaseSamples = CInt(Math.Round(relSec * sr))
                Dim stopIdx = Math.Min(totalSamples, noteEndIdx + releaseSamples)

                Dim freq = 440.0 * Math.Pow(2.0, (n.MidiNote - 69) / 12.0)
                Dim vel = Math.Clamp(n.Velocity, 0.05, 1.0) * 0.22
                Dim panNorm = Math.Clamp((n.MidiNote - 60) / 36.0, -0.5, 0.5)
                Dim gainL = 1.0 - Math.Max(0.0, panNorm)
                Dim gainR = 1.0 + Math.Min(0.0, panNorm)
                Dim attackSamples = Math.Max(1, CInt(Math.Round(0.008 * sr)))

                For i As Integer = startIdx To stopIdx - 1
                    Dim t = (i - startIdx) / CDbl(sr)
                    Dim env As Double
                    If i < startIdx + attackSamples Then
                        env = (i - startIdx) / CDbl(attackSamples)
                    ElseIf i < noteEndIdx Then
                        env = Math.Exp(-1.8 * t)
                    Else
                        Dim releasePos = (i - noteEndIdx) / CDbl(Math.Max(1, releaseSamples))
                        env = Math.Exp(-1.8 * (endSec - startSec)) * Math.Max(0.0, 1.0 - releasePos)
                    End If

                    Dim phase = 2.0 * Math.PI * freq * t
                    Dim sample = (Math.Sin(phase) + brightness * 0.45 * Math.Sin(2.0 * phase) + brightness * 0.15 * Math.Sin(3.0 * phase)) * env * vel
                    left(i) += sample * gainL
                    right(i) += sample * gainR
                Next
            Next
        End If

        For i As Integer = 0 To totalSamples - 1
            left(i) = Math.Tanh(left(i))
            right(i) = Math.Tanh(right(i))
        Next

        Return New InstrumentRenderResult With {
            .Left = left,
            .Right = right,
            .SampleRate = sr
        }
    End Function

    Public Function CreateInstrumentEditor(instrumentId As String, configJson As String, onConfigChanged As Action(Of String)) As FrameworkElement Implements IInstrumentPlugin.CreateInstrumentEditor
        Dim cfg = ParsePianoConfig(configJson)
        Dim panel = New StackPanel With {.Margin = New Thickness(4)}
        panel.Children.Add(New TextBlock With {
            .Text = "官方电钢合成参数 (VB.NET UI)",
            .FontWeight = FontWeights.SemiBold,
            .Margin = New Thickness(0, 0, 0, 6)
        })

        Dim brightBox = AddLabeledNumberRow(panel, "泛音亮度 (0~1):", cfg.Brightness.ToString("0.##"))
        Dim relBox = AddLabeledNumberRow(panel, "释音时长 (秒):", cfg.ReleaseSeconds.ToString("0.##"))

        Dim applyBtn = New Button With {.Content = "应用音色参数", .Margin = New Thickness(0, 6, 0, 0)}
        AddHandler applyBtn.Click, Sub()
                                       Dim val As Double
                                       If Double.TryParse(brightBox.Text, val) Then cfg.Brightness = Math.Clamp(val, 0.0, 1.0)
                                       If Double.TryParse(relBox.Text, val) Then cfg.ReleaseSeconds = Math.Clamp(val, 0.02, 2.0)
                                       onConfigChanged?.Invoke(JsonSerializer.Serialize(cfg))
                                   End Sub
        panel.Children.Add(applyBtn)
        Return panel
    End Function

    ' ------------------------------------------------------------------
    ' 5. Standalone WPF Tool Window
    ' ------------------------------------------------------------------
    Public Function GetMenuItems() As IReadOnlyList(Of PluginMenuItemDescriptor) Implements IUiExtensionPlugin.GetMenuItems
        Return New List(Of PluginMenuItemDescriptor) From {
            New PluginMenuItemDescriptor With {
                .Id = "score_stats",
                .Title = "工程统计与快速移调 (VB.NET 窗口)",
                .Category = "官方工具",
                .Description = "显示当前工程的歌手、乐器、音符数并提供快捷移调按钮。"
            }
        }
    End Function

    Public Function CreateToolWindow(itemId As String, host As IPluginHostContext) As Window Implements IUiExtensionPlugin.CreateToolWindow
        If Not String.Equals(itemId, "score_stats", StringComparison.OrdinalIgnoreCase) Then Return Nothing

        Dim win = New Window With {
            .Title = "官方扩展：工程统计与快捷工具 (VB.NET)",
            .Width = 420,
            .Height = 300,
            .WindowStartupLocation = WindowStartupLocation.CenterScreen,
            .Background = New SolidColorBrush(Color.FromRgb(30, 32, 38)),
            .Foreground = Brushes.WhiteSmoke
        }

        Dim root = New StackPanel With {.Margin = New Thickness(16)}
        Dim summaryText = New TextBlock With {.TextWrapping = TextWrapping.Wrap, .Margin = New Thickness(0, 0, 0, 12)}

        Dim updateText = Sub()
                             If host?.CurrentProject Is Nothing Then
                                 summaryText.Text = "当前未加载工程。"
                                 Return
                             End If
                             Dim p = host.CurrentProject
                             Dim noteCount = p.Lyrics.Sum(Function(l) l.Segments.Count)
                             summaryText.Text = $"工程名称：{p.Name}{Environment.NewLine}" &
                                                $"BPM：{p.Bpm:0.#} · 拍型：{p.BeatsPerBar}/{p.BeatUnit}{Environment.NewLine}" &
                                                $"歌手：{p.Singers.Count} · 歌词库：{p.Lyrics.Count} · 参数集：{p.ParameterSets.Count}{Environment.NewLine}" &
                                                $"乐器轨：{p.InstrumentTracks.Count} · 歌声总音符：{noteCount} · 总拍长：{p.TotalBeats:0.##}"
                         End Sub

        updateText()
        AddHandler host.ProjectChanged, Sub() win.Dispatcher.Invoke(updateText)

        Dim row = New StackPanel With {.Orientation = Orientation.Horizontal}
        Dim upBtn = New Button With {.Content = "选中歌词 +1 半音", .Padding = New Thickness(10, 6, 10, 6), .Margin = New Thickness(0, 0, 8, 0)}
        Dim downBtn = New Button With {.Content = "选中歌词 -1 半音", .Padding = New Thickness(10, 6, 10, 6)}
        AddHandler upBtn.Click, Sub() ExecuteScoreAction("transpose_up", host)
        AddHandler downBtn.Click, Sub() ExecuteScoreAction("transpose_down", host)
        row.Children.Add(upBtn)
        row.Children.Add(downBtn)

        root.Children.Add(New TextBlock With {
            .Text = "VB.NET 官方插件工具窗口",
            .FontSize = 15,
            .FontWeight = FontWeights.Bold,
            .Margin = New Thickness(0, 0, 0, 10)
        })
        root.Children.Add(summaryText)
        root.Children.Add(row)
        win.Content = root
        Return win
    End Function

    ' ------------------------------------------------------------------
    ' 6. Embedded Workspace View ("其他 UI")
    ' ------------------------------------------------------------------
    Public Function GetWorkspaceViews() As IReadOnlyList(Of WorkspaceViewDescriptor) Implements IWorkspaceViewPlugin.GetWorkspaceViews
        Return New List(Of WorkspaceViewDescriptor) From {
            New WorkspaceViewDescriptor With {
                .Id = "mixer_console",
                .Title = "混音台与乐器总览 (插件 UI)",
                .Description = "由官方 VB.NET 插件提供的扩展工作区视图：直观查看歌手/乐器轨/总轨效果状态。"
            }
        }
    End Function

    Public Function CreateWorkspaceView(viewId As String, host As IPluginHostContext) As FrameworkElement Implements IWorkspaceViewPlugin.CreateWorkspaceView
        Dim container = New Border With {
            .Background = New SolidColorBrush(Color.FromRgb(26, 27, 32)),
            .Padding = New Thickness(16)
        }
        Dim stack = New StackPanel()
        Dim header = New TextBlock With {
            .Text = "混音台与乐器总览（官方 VB.NET 扩展 UI 视图）",
            .FontSize = 16,
            .FontWeight = FontWeights.SemiBold,
            .Foreground = Brushes.White,
            .Margin = New Thickness(0, 0, 0, 10)
        }
        Dim listPanel = New StackPanel()

        Dim refreshView = Sub()
                              listPanel.Children.Clear()
                              Dim p = host?.CurrentProject
                              If p Is Nothing Then Return
                              For Each singer In p.Singers
                                  listPanel.Children.Add(New TextBlock With {
                                      .Text = $"[歌手] {singer.Name} | 启用={singer.Enabled} | 增益={singer.MixGain:0.##} | 效果={singer.Effects.Count}",
                                      .Foreground = New SolidColorBrush(Color.FromRgb(210, 225, 245)),
                                      .Margin = New Thickness(0, 3, 0, 3)
                                  })
                              Next
                              For Each inst In p.InstrumentTracks
                                  listPanel.Children.Add(New TextBlock With {
                                      .Text = $"[乐器] {inst.Name} ({inst.InstrumentId}) | 启用={inst.Enabled} | 音符={inst.Notes.Count} | 增益={inst.MixGain:0.##}",
                                      .Foreground = New SolidColorBrush(Color.FromRgb(185, 235, 200)),
                                      .Margin = New Thickness(0, 3, 0, 3)
                                  })
                              Next
                              listPanel.Children.Add(New TextBlock With {
                                  .Text = $"[总轨效果] 共 {p.MasterEffects.Count} 个效果插槽",
                                  .Foreground = New SolidColorBrush(Color.FromRgb(240, 210, 165)),
                                  .Margin = New Thickness(0, 8, 0, 0)
                              })
                          End Sub

        refreshView()
        If host IsNot Nothing Then
            AddHandler host.ProjectChanged, Sub() container.Dispatcher.Invoke(refreshView)
        End If

        stack.Children.Add(header)
        stack.Children.Add(New ScrollViewer With {.Content = listPanel, .MaxHeight = 460})
        container.Child = stack
        Return container
    End Function

    ' ------------------------------------------------------------------
    ' 7. Import / Export
    ' ------------------------------------------------------------------
    Public Function GetExportFormats() As IReadOnlyList(Of FileFormatDescriptor) Implements IProjectExporterPlugin.GetExportFormats
        Return New List(Of FileFormatDescriptor) From {
            New FileFormatDescriptor With {
                .Id = "ust",
                .Name = "UTAU 工程文件 (*.ust)",
                .Extension = ".ust",
                .Filter = "UTAU 工程文件 (*.ust)|*.ust"
            },
            New FileFormatDescriptor With {
                .Id = "midi",
                .Name = "标准 MIDI 文件 (*.mid)",
                .Extension = ".mid",
                .Filter = "标准 MIDI 文件 (*.mid)|*.mid"
            },
            New FileFormatDescriptor With {
                .Id = "vbn_notes",
                .Name = "VocalB1 音符简表 (*.vbn.json)",
                .Extension = ".vbn.json",
                .Filter = "VocalB1 音符简表 (*.vbn.json)|*.vbn.json"
            }
        }
    End Function

    Public Sub ExportProject(formatId As String, project As ProjectDocument, filePath As String, host As IPluginHostContext) Implements IProjectExporterPlugin.ExportProject
        If project Is Nothing OrElse String.IsNullOrWhiteSpace(filePath) Then Return
        Select Case formatId
            Case "ust"
                UstMidiInterop.ExportUst(project, filePath)
                Return
            Case "midi"
                UstMidiInterop.ExportMidi(project, filePath)
                Return
        End Select

        Dim payload = New With {
            .name = project.Name,
            .bpm = project.Bpm,
            .lyrics = project.Lyrics.Select(Function(l) New With {
                .name = l.Name,
                .notes = l.Segments.Select(Function(s) New With {
                    .lyric = s.LyricOverride,
                    .pitch = s.DstPitch,
                    .beatStart = s.BeatStart,
                    .beatEnd = s.BeatEnd
                }).ToList()
            }).ToList()
        }
        File.WriteAllText(filePath, JsonSerializer.Serialize(payload, New JsonSerializerOptions With {.WriteIndented = True}))
    End Sub

    Public Function GetImportFormats() As IReadOnlyList(Of FileFormatDescriptor) Implements IProjectImporterPlugin.GetImportFormats
        Return New List(Of FileFormatDescriptor) From {
            New FileFormatDescriptor With {
                .Id = "ust",
                .Name = "UTAU 工程文件 (*.ust)",
                .Extension = ".ust",
                .Filter = "UTAU 工程文件 (*.ust)|*.ust"
            },
            New FileFormatDescriptor With {
                .Id = "midi",
                .Name = "标准 MIDI 文件 (*.mid)",
                .Extension = ".mid",
                .Filter = "标准 MIDI 文件 (*.mid)|*.mid"
            },
            New FileFormatDescriptor With {
                .Id = "lrc",
                .Name = "LRC 时间轴歌词 (*.lrc)",
                .Extension = ".lrc",
                .Filter = "LRC 歌词文件 (*.lrc)|*.lrc"
            },
            New FileFormatDescriptor With {
                .Id = "vsqx",
                .Name = "Vocaloid VSQX 工程 (*.vsqx)",
                .Extension = ".vsqx",
                .Filter = "Vocaloid VSQX 文件 (*.vsqx)|*.vsqx"
            },
            New FileFormatDescriptor With {
                .Id = "vbn_notes",
                .Name = "VocalB1 音符简表 (*.vbn.json)",
                .Extension = ".vbn.json",
                .Filter = "VocalB1 音符简表 (*.vbn.json)|*.vbn.json"
            }
        }
    End Function

    Public Function ImportProject(formatId As String, filePath As String, host As IPluginHostContext) As ProjectDocument Implements IProjectImporterPlugin.ImportProject
        Return Nothing
    End Function

    Public Function ImportLyric(formatId As String, filePath As String, host As IPluginHostContext) As LyricDocument Implements IProjectImporterPlugin.ImportLyric
        If Not File.Exists(filePath) Then Return Nothing
        Select Case formatId
            Case "ust"
                Return UstMidiInterop.ImportUst(filePath)
            Case "midi"
                Return UstMidiInterop.ImportMidi(filePath)
            Case "lrc"
                Dim bpm = If(host?.CurrentProject IsNot Nothing, host.CurrentProject.Bpm, 120.0)
                Return UstMidiInterop.ImportLrc(filePath, bpm)
            Case "vsqx"
                Return UstMidiInterop.ImportVsqx(filePath)
        End Select

        Using doc = JsonDocument.Parse(File.ReadAllText(filePath))
            Dim root = doc.RootElement
            Dim lyric = New LyricDocument With {
                .Name = Path.GetFileNameWithoutExtension(filePath),
                .ResolveFromVoicebank = True
            }
            Dim lyricsEl As JsonElement
            If root.TryGetProperty("lyrics", lyricsEl) AndAlso lyricsEl.ValueKind = JsonValueKind.Array AndAlso lyricsEl.GetArrayLength() > 0 Then
                Dim first = lyricsEl(0)
                Dim notesEl As JsonElement
                If first.TryGetProperty("notes", notesEl) AndAlso notesEl.ValueKind = JsonValueKind.Array Then
                    For Each item In notesEl.EnumerateArray()
                        Dim txt = If(item.TryGetProperty("lyric", Nothing), item.GetProperty("lyric").GetString(), "あ")
                        Dim pitch = If(item.TryGetProperty("pitch", Nothing), item.GetProperty("pitch").GetString(), "D4")
                        Dim bStart = If(item.TryGetProperty("beatStart", Nothing), item.GetProperty("beatStart").GetDouble(), 1.0)
                        Dim bEnd = If(item.TryGetProperty("beatEnd", Nothing), item.GetProperty("beatEnd").GetDouble(), bStart + 1.0)
                        lyric.Segments.Add(New VoiceSegment With {
                            .LyricOverride = If(txt, "あ"),
                            .Phoneme = If(txt, "あ"),
                            .DstPitch = If(pitch, "D4"),
                            .SrcPitch = "D4",
                            .BeatStart = bStart,
                            .BeatEnd = bEnd
                        })
                    Next
                End If
            End If
            lyric.Phrase = LyricPhrase.FromSegments(lyric.Segments)
            Return lyric
        End Using
    End Function

    ' ------------------------------------------------------------------
    ' Helpers
    ' ------------------------------------------------------------------
    Private Shared Function ParseDelayConfig(json As String) As DelayConfig
        Try
            If Not String.IsNullOrWhiteSpace(json) Then
                Dim parsed = JsonSerializer.Deserialize(Of DelayConfig)(json, New JsonSerializerOptions With {.PropertyNameCaseInsensitive = True})
                If parsed IsNot Nothing Then Return parsed
            End If
        Catch
        End Try
        Return New DelayConfig()
    End Function

    Private Shared Function ParsePianoConfig(json As String) As PianoConfig
        Try
            If Not String.IsNullOrWhiteSpace(json) Then
                Dim parsed = JsonSerializer.Deserialize(Of PianoConfig)(json, New JsonSerializerOptions With {.PropertyNameCaseInsensitive = True})
                If parsed IsNot Nothing Then Return parsed
            End If
        Catch
        End Try
        Return New PianoConfig()
    End Function

    Private Shared Function AddLabeledNumberRow(parent As StackPanel, label As String, initial As String) As TextBox
        Dim row = New Grid With {.Margin = New Thickness(0, 2, 0, 2)}
        row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(110)})
        row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        Dim lbl = New TextBlock With {.Text = label, .VerticalAlignment = VerticalAlignment.Center}
        Dim box = New TextBox With {.Text = initial}
        Grid.SetColumn(lbl, 0)
        Grid.SetColumn(box, 1)
        row.Children.Add(lbl)
        row.Children.Add(box)
        parent.Children.Add(row)
        Return box
    End Function
End Class
