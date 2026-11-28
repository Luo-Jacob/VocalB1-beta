Imports VocalB1.App.Services
Imports VocalB1.Core.Models

Namespace Controls

    ''' <summary>
    ''' Display text for the parameter graph and its node inspector.
    ''' </summary>
    Public Module NodeText

        Public Function Title(node As ParameterNode) As String
            Return LanguageService.Translate(node.DisplayTitle)
        End Function

        Public Function Socket(name As String) As String
            Return LanguageService.Translate(name)
        End Function

        Public Function Field(f As VoicebankField) As String
            If String.Equals(f.Key, "breath.factor", StringComparison.Ordinal) Then
                Return LanguageService.Translate("气声系数")
            End If

            Dim index = ParameterKeys.FormantIndexOf(f.Key)
            Return If(index >= 0,
                LanguageService.TranslateFormat("F{0} 位置 (Hz)", index + 1),
                LanguageService.Translate(f.Label))
        End Function

        Public Function ParameterLabel(key As String) As String
            Dim definition As ParameterKeys.Definition = Nothing
            If Not ParameterKeys.TryGet(key, definition) Then
                Return LanguageService.Translate("未指定参数")
            End If

            If key.StartsWith("followRatio.", StringComparison.Ordinal) Then
                Return LanguageService.TranslateFormat("共振峰跟随 {0}", IndexAfterDot(key) + 1)
            End If
            If key.StartsWith("bandRatios.", StringComparison.Ordinal) Then
                Return LanguageService.TranslateFormat("频带增益 {0}", IndexAfterDot(key) + 1)
            End If
            If key.StartsWith(ParameterKeys.FormantBandwidthPrefix, StringComparison.Ordinal) Then
                Return LanguageService.TranslateFormat("F{0} 带宽 (Hz)", definition.FormantIndex + 1)
            End If
            If key.StartsWith(ParameterKeys.FormantGainPrefix, StringComparison.Ordinal) Then
                Return LanguageService.TranslateFormat("F{0} 增益", definition.FormantIndex + 1)
            End If
            If key.StartsWith(ParameterKeys.FormantPrefix, StringComparison.Ordinal) Then
                Return LanguageService.TranslateFormat("F{0} 位置 (Hz)", definition.FormantIndex + 1)
            End If

            Return LanguageService.Translate(definition.Label)
        End Function

        Public Function Subtitle(node As ParameterNode) As String
            Select Case node.Kind
                Case NodeKind.Number
                    Return $"= {node.Value:0.###}"
                Case NodeKind.TimeInput
                    Return GlobalName(node.Global)
                Case NodeKind.ParameterInput
                    Return ParameterLabel(node.Text)
                Case NodeKind.TimeCurve
                    Return If(node.Curve.Points.Count = 0,
                        LanguageService.Translate("空曲线"),
                        LanguageService.TranslateFormat("{0} 个关键点", node.Curve.Points.Count))
                Case NodeKind.TimeGradient
                    Return LanguageService.TranslateFormat(
                        "{0:0.###} → {1:0.###}（{2:0.##}-{3:0.##} 拍）",
                        node.Value, node.ValueB, node.StartBeat, node.EndBeat)
                Case NodeKind.Noise, NodeKind.Random
                    Return $"±{node.Amplitude:0.###}"
                Case NodeKind.MathUnary, NodeKind.MathBinary
                    Return node.Function
                Case NodeKind.MapRange
                    Return LanguageService.Translate("钳制重映射")
                Case NodeKind.Clamp
                    Return LanguageService.Translate("钳制到输入范围")
                Case NodeKind.Mix
                    Return "A ↔ B"
                Case NodeKind.Separate
                    Return "1 → 3"
                Case NodeKind.Combine
                    Return "3 → 1"
                Case NodeKind.CurveRemap
                    Return If(node.Curve.Points.Count = 0,
                        LanguageService.Translate("直通"),
                        LanguageService.TranslateFormat("曲线 {0} 点", node.Curve.Points.Count))
                Case NodeKind.VowelManager
                    Return $"F{node.FormantIndex + 1} · {VowelText(node.Text)}"
                Case NodeKind.BreathManager
                    Return $"{node.BreathOutput} · {VowelText(node.Text)}"
                Case NodeKind.ParameterOutput
                    Return LanguageService.Translate("四路汇总 → 生效")
                Case NodeKind.VoicebankData
                    Return LanguageService.Translate("当前歌手声库")
                Case NodeKind.FieldDecompose
                    Return Field(VoicebankField.Get(node.Field))
                Case NodeKind.FormantPosition
                    Return LanguageService.Translate("F1~F7 → 位置")
                Case NodeKind.FormantGain
                    Return LanguageService.Translate("F1~F7 → 增益")
                Case NodeKind.FormantBandwidth
                    Return LanguageService.Translate("F1~F7 → 带宽")
                Case NodeKind.BreathParameters
                    Return LanguageService.Translate("4 项 → 气声")
                Case NodeKind.Add
                    Return "A + B"
                Case NodeKind.Subtract
                    Return "A − B"
                Case NodeKind.Multiply
                    Return "A × B"
                Case NodeKind.Divide
                    Return "A ÷ B"
                Case Else
                    Return node.Subtitle
            End Select
        End Function

        Public Function GlobalName(key As String) As String
            Select Case key.ToLowerInvariant()
                Case "time" : Return LanguageService.Translate("时间（秒）")
                Case "beat" : Return LanguageService.Translate("拍")
                Case "progress" : Return LanguageService.Translate("进度")
                Case "pitchhz" : Return LanguageService.Translate("音高 (Hz)")
                Case "pitch" : Return LanguageService.Translate("音高（半音）")
                Case "vowelindex" : Return LanguageService.Translate("元音序号")
                Case "singerindex" : Return LanguageService.Translate("歌手序号")
                Case "singercount" : Return LanguageService.Translate("歌手总数")
                Case "frame" : Return LanguageService.Translate("帧序号")
                Case Else : Return key
            End Select
        End Function

        Private Function VowelText(text As String) As String
            Return If(String.IsNullOrWhiteSpace(text), LanguageService.Translate("歌词元音"), text)
        End Function

        Private Function IndexAfterDot(key As String) As Integer
            Dim idx = key.LastIndexOf("."c)
            Dim parsed As Integer
            Return If(idx >= 0 AndAlso Integer.TryParse(key.Substring(idx + 1), parsed), parsed, 0)
        End Function

    End Module

End Namespace
