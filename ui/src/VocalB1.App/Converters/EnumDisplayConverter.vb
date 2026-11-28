Imports System.Globalization
Imports System.Windows.Data
Imports VocalB1.App.Services
Imports VocalB1.Core.Models

Namespace Converters

    ''' <summary>Chinese labels for the node enums, so the editor does not show raw enum names.</summary>
    Public NotInheritable Class EnumDisplayConverter
        Implements IValueConverter

        Public Function Convert(value As Object, targetType As Type, parameter As Object, culture As CultureInfo) As Object Implements IValueConverter.Convert
            Dim raw As String = If(value Is Nothing, String.Empty, value.ToString())
            If TypeOf value Is NodeKind Then
                Select Case CType(value, NodeKind)
                    Case NodeKind.Number : raw = "数值"
                    Case NodeKind.TimeInput : raw = "时间输入"
                    Case NodeKind.ParameterInput : raw = "参数读取"
                    Case NodeKind.TimeCurve : raw = "时间曲线"
                    Case NodeKind.TimeGradient : raw = "时间渐变"
                    Case NodeKind.Noise : raw = "噪波"
                    Case NodeKind.Random : raw = "随机抖动"
                    Case NodeKind.MathUnary : raw = "一元函数"
                    Case NodeKind.MathBinary : raw = "二元函数"
                    Case NodeKind.MapRange : raw = "范围映射"
                    Case NodeKind.Clamp : raw = "限制范围"
                    Case NodeKind.Mix : raw = "混合"
                    Case NodeKind.Separate : raw = "拆分"
                    Case NodeKind.Combine : raw = "合并"
                    Case NodeKind.CurveRemap : raw = "曲线映射"
                    Case NodeKind.VowelManager : raw = "元音管理器"
                    Case NodeKind.BreathManager : raw = "气声管理器"
                    Case NodeKind.ParameterOutput : raw = "参数输出"
                    Case NodeKind.Add : raw = "加法 +"
                    Case NodeKind.Subtract : raw = "减法 −"
                    Case NodeKind.Multiply : raw = "乘法 ×"
                    Case NodeKind.Divide : raw = "除法 ÷"
                    Case NodeKind.VoicebankData : raw = "声库数据"
                    Case NodeKind.FieldDecompose : raw = "字段分解"
                    Case NodeKind.FormantPosition : raw = "共振峰位置"
                    Case NodeKind.FormantGain : raw = "共振峰增益"
                    Case NodeKind.FormantBandwidth : raw = "共振峰带宽"
                    Case NodeKind.BreathParameters : raw = "气声参数"
                    Case NodeKind.PluginNode : raw = "插件节点"
                End Select
            End If
            Return LanguageService.Translate(raw)
        End Function

        Public Function ConvertBack(value As Object, targetType As Type, parameter As Object, culture As CultureInfo) As Object Implements IValueConverter.ConvertBack
            Throw New NotSupportedException()
        End Function
    End Class

End Namespace
