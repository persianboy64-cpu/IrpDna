Attribute VB_Name = "modIRPTextUtils"
Option Explicit

' Central Persian/Arabic text normalization for all IRP modules.
' All Unicode characters are constructed with ChrW; no Persian literals.

Public Function IRP_NormalizeText(ByVal Value As Variant) As String
    Dim s As String
    Dim i As Long
    Dim code As Long

    On Error GoTo SafeExit
    If IsError(Value) Or IsNull(Value) Or IsEmpty(Value) Then Exit Function

    s = CStr(Value)

    ' Arabic Yeh / Alef Maksura -> Persian Yeh
    s = Replace(s, ChrW(1610), ChrW(1740))
    s = Replace(s, ChrW(1609), ChrW(1740))
    ' Arabic Kaf -> Persian Keheh
    s = Replace(s, ChrW(1603), ChrW(1705))
    ' Common Arabic variants of Heh
    s = Replace(s, ChrW(1577), ChrW(1607))
    s = Replace(s, ChrW(1728), ChrW(1607))

    ' Arabic and Persian digits -> ASCII digits
    For i = 0 To 9
        s = Replace(s, ChrW(1632 + i), ChrW(48 + i))
        s = Replace(s, ChrW(1776 + i), ChrW(48 + i))
    Next i

    ' Whitespace and invisible formatting characters
    s = Replace(s, ChrW(160), ChrW(32))
    s = Replace(s, ChrW(8204), ChrW(32))
    s = Replace(s, ChrW(8205), ChrW(32))
    s = Replace(s, ChrW(8206), vbNullString)
    s = Replace(s, ChrW(8207), vbNullString)
    s = Replace(s, ChrW(8234), vbNullString)
    s = Replace(s, ChrW(8235), vbNullString)
    s = Replace(s, ChrW(8236), vbNullString)
    s = Replace(s, ChrW(8237), vbNullString)
    s = Replace(s, ChrW(8238), vbNullString)
    s = Replace(s, ChrW(65279), vbNullString)
    s = Replace(s, ChrW(1600), vbNullString) ' Tatweel

    ' Remove Arabic diacritics (U+064B..U+065F and U+0670)
    For code = 1611 To 1631
        s = Replace(s, ChrW(code), vbNullString)
    Next code
    s = Replace(s, ChrW(1648), vbNullString)

    s = Trim$(s)
    Do While InStr(1, s, ChrW(32) & ChrW(32), vbBinaryCompare) > 0
        s = Replace(s, ChrW(32) & ChrW(32), ChrW(32))
    Loop

    IRP_NormalizeText = s
    Exit Function
SafeExit:
    IRP_NormalizeText = vbNullString
End Function

Public Function IRP_TextEquals(ByVal A As Variant, ByVal B As Variant, _
                               Optional ByVal IgnoreCase As Boolean = False) As Boolean
    Dim aText As String, bText As String
    aText = IRP_NormalizeText(A)
    bText = IRP_NormalizeText(B)
    If IgnoreCase Then
        IRP_TextEquals = (StrComp(aText, bText, vbTextCompare) = 0)
    Else
        IRP_TextEquals = (StrComp(aText, bText, vbBinaryCompare) = 0)
    End If
End Function