Imports System.Windows.Media

Namespace Controls

    ''' <summary>
    ''' Muted per-singer colors used by the stage and the curve editor.
    ''' </summary>
    Friend Module ChorusPalette

        Private ReadOnly Dark As Color() = {
            Color.FromRgb(&H6F, &HA8, &HA0),
            Color.FromRgb(&HC3, &HA1, &H5C),
            Color.FromRgb(&H7E, &H9B, &HC0),
            Color.FromRgb(&HA3, &H8B, &HBE),
            Color.FromRgb(&HC0, &H84, &H78),
            Color.FromRgb(&H8D, &HA3, &H6A),
            Color.FromRgb(&H9A, &H9A, &HA6),
            Color.FromRgb(&HB8, &H96, &HA2)
        }

        Private ReadOnly Light As Color() = {
            Color.FromRgb(&H3D, &H7A, &H72),
            Color.FromRgb(&H97, &H74, &H2F),
            Color.FromRgb(&H4A, &H6E, &H96),
            Color.FromRgb(&H6E, &H57, &H94),
            Color.FromRgb(&H95, &H56, &H4C),
            Color.FromRgb(&H5F, &H73, &H40),
            Color.FromRgb(&H5E, &H5E, &H6A),
            Color.FromRgb(&H86, &H5C, &H6C)
        }

        Public Function [For](index As Integer, isLight As Boolean) As Color
            Dim palette = If(isLight, Light, Dark)
            Return palette(Math.Abs(index) Mod Dark.Length)
        End Function

    End Module

End Namespace
