Imports System.Globalization
Imports System.Windows
Imports System.Windows.Data
Imports VocalB1.Core.Models

Namespace Converters

    ''' <summary>
    ''' Shows only the inspector fields that the selected node kind actually evaluates.
    ''' </summary>
    Public NotInheritable Class NodeFieldVisibilityConverter
        Implements IValueConverter

        Public Function Convert(value As Object, targetType As Type, parameter As Object, culture As CultureInfo) As Object Implements IValueConverter.Convert
            If Not (TypeOf value Is NodeKind) OrElse Not (TypeOf parameter Is String) Then
                Return Visibility.Visible
            End If
            Dim kind = CType(value, NodeKind)
            Dim fieldName = CType(parameter, String)
            Return If(Shows(kind, fieldName), Visibility.Visible, Visibility.Collapsed)
        End Function

        Public Function ConvertBack(value As Object, targetType As Type, parameter As Object, culture As CultureInfo) As Object Implements IValueConverter.ConvertBack
            Throw New NotSupportedException()
        End Function

        Private Shared Function Shows(kind As NodeKind, fieldName As String) As Boolean
            Select Case fieldName
                Case "ValueA"
                    Return kind = NodeKind.Number OrElse kind = NodeKind.TimeCurve OrElse kind = NodeKind.TimeGradient
                Case "ValueB"
                    Return kind = NodeKind.TimeGradient
                Case "Function"
                    Return kind = NodeKind.MathUnary OrElse kind = NodeKind.MathBinary
                Case "Global"
                    Return kind = NodeKind.TimeInput
                Case "Beats"
                    Return kind = NodeKind.TimeGradient
                Case "Vowel"
                    Return kind = NodeKind.VowelManager OrElse kind = NodeKind.BreathManager
                Case "FormantIndex"
                    Return kind = NodeKind.VowelManager
                Case "BreathOutput"
                    Return kind = NodeKind.BreathManager
                Case "Manual"
                    Return kind = NodeKind.VowelManager OrElse kind = NodeKind.BreathManager
                Case "UseVoicebank"
                    Return kind = NodeKind.VowelManager OrElse kind = NodeKind.BreathManager
                Case "Field"
                    Return kind = NodeKind.FieldDecompose
                Case "ParameterKey"
                    Return kind = NodeKind.ParameterInput
                Case "Amplitude"
                    Return kind = NodeKind.Noise OrElse kind = NodeKind.Random
                Case "Curve"
                    Return kind = NodeKind.TimeCurve OrElse kind = NodeKind.CurveRemap
                Case "Inputs"
                    Dim def = NodeCatalog.Get(kind)
                    Return def.Inputs.Length > 0 AndAlso Not IsSummary(kind) AndAlso def.Inputs.All(Function(s) s.Type = SocketType.Scalar)
                Case "SummaryHint"
                    Return IsSummary(kind)
                Case Else
                    Return True
            End Select
        End Function

        Private Shared Function IsSummary(kind As NodeKind) As Boolean
            Return kind = NodeKind.FormantPosition OrElse kind = NodeKind.FormantGain OrElse kind = NodeKind.FormantBandwidth OrElse kind = NodeKind.BreathParameters
        End Function
    End Class

End Namespace
