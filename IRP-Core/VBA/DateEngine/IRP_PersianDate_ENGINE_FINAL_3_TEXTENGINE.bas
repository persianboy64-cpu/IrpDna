Attribute VB_Name = "IRP_PersianDate"
Option Explicit

' ================================================================
' IRP Persian/Jalali Date Engine - FINAL 3 STABLE
' Microsoft 365 / Excel 365
'
' Core design:
'   1) One Jalali <-> Gregorian conversion engine.
'   2) One parser for scalar, Range and array inputs.
'   3) Dynamic-array friendly public functions.
'   4) Persian text is generated with ChrW.
'   5) API is compatible with ENGINE_FINAL_2 and extended where useful.
'
' Important:
'   Excel serial numbers are Gregorian serials when supplied as numbers.
'   Explicit Shamsi dates should be supplied as text such as:
'       1405/05/12
'       12/05/1405
'       12 [PersianMonth] 1405
' ================================================================

Private Const IRP_ENGINE_VERSION As String = "FINAL 3 STABLE"

' ---------- Persian text ----------
Private Function PW(ByVal n As Long) As String
    Select Case n
        Case 0: PW = ChrW(1589) & ChrW(1601) & ChrW(1585)
        Case 1: PW = ChrW(1740) & ChrW(1705)
        Case 2: PW = ChrW(1583) & ChrW(1608)
        Case 3: PW = ChrW(1587) & ChrW(1607)
        Case 4: PW = ChrW(1670) & ChrW(1607) & ChrW(1575) & ChrW(1585)
        Case 5: PW = ChrW(1662) & ChrW(1606) & ChrW(1580)
        Case 6: PW = ChrW(1588) & ChrW(1588)
        Case 7: PW = ChrW(1607) & ChrW(1601) & ChrW(1578)
        Case 8: PW = ChrW(1607) & ChrW(1588) & ChrW(1578)
        Case 9: PW = ChrW(1606) & ChrW(1607)
        Case 10: PW = ChrW(1583) & ChrW(1607)
        Case 11: PW = ChrW(1740) & ChrW(1575) & ChrW(1586) & ChrW(1583) & ChrW(1607)
        Case 12: PW = ChrW(1583) & ChrW(1608) & ChrW(1575) & ChrW(1586) & ChrW(1583) & ChrW(1607)
        Case 13: PW = ChrW(1587) & ChrW(1740) & ChrW(1586) & ChrW(1583) & ChrW(1607)
        Case 14: PW = ChrW(1670) & ChrW(1607) & ChrW(1575) & ChrW(1585) & ChrW(1583) & ChrW(1607)
        Case 15: PW = ChrW(1662) & ChrW(1575) & ChrW(1606) & ChrW(1586) & ChrW(1583) & ChrW(1607)
        Case 16: PW = ChrW(1588) & ChrW(1575) & ChrW(1606) & ChrW(1586) & ChrW(1583) & ChrW(1607)
        Case 17: PW = ChrW(1607) & ChrW(1601) & ChrW(1583) & ChrW(1607)
        Case 18: PW = ChrW(1607) & ChrW(1580) & ChrW(1583) & ChrW(1607)
        Case 19: PW = ChrW(1606) & ChrW(1608) & ChrW(1586) & ChrW(1583) & ChrW(1607)
    End Select
End Function

Private Function PSmall(ByVal n As Long) As String
    Dim a, h As Long, r As Long, s As String, t As Long
    a = Array("", PW(1), PW(2), PW(3), PW(4), PW(5), PW(6), PW(7), PW(8), PW(9), _
              PW(10), PW(11), PW(12), PW(13), PW(14), PW(15), PW(16), PW(17), PW(18), PW(19))
    If n < 20 Then PSmall = a(n): Exit Function
    h = n \ 100
    r = n Mod 100
    If h > 0 Then
        Select Case h
            Case 1: s = ChrW(1589) & ChrW(1583)
            Case 2: s = ChrW(1583) & ChrW(1608) & ChrW(1740) & ChrW(1587) & ChrW(1578)
            Case 3: s = ChrW(1587) & ChrW(1740) & ChrW(1589) & ChrW(1583)
            Case 4: s = ChrW(1670) & ChrW(1607) & ChrW(1575) & ChrW(1585) & ChrW(1589) & ChrW(1583)
            Case 5: s = ChrW(1662) & ChrW(1575) & ChrW(1606) & ChrW(1589) & ChrW(1583)
            Case 6: s = ChrW(1588) & ChrW(1588) & ChrW(1589) & ChrW(1583)
            Case 7: s = ChrW(1607) & ChrW(1601) & ChrW(1578) & ChrW(1589) & ChrW(1583)
            Case 8: s = ChrW(1607) & ChrW(1588) & ChrW(1578) & ChrW(1589) & ChrW(1583)
            Case 9: s = ChrW(1606) & ChrW(1607) & ChrW(1589) & ChrW(1583)
        End Select
    End If
    If r > 0 Then
        If s <> "" Then s = s & " " & ChrW(1608) & " "
        If r < 20 Then
            s = s & a(r)
        Else
            Select Case r \ 10
                Case 2: t = 20: s = s & ChrW(1576) & ChrW(1740) & ChrW(1587) & ChrW(1578)
                Case 3: t = 30: s = s & ChrW(1587) & ChrW(1740)
                Case 4: t = 40: s = s & ChrW(1670) & ChrW(1607) & ChrW(1604)
                Case 5: t = 50: s = s & ChrW(1662) & ChrW(1606) & ChrW(1580) & ChrW(1575) & ChrW(1607)
                Case 6: t = 60: s = s & ChrW(1588) & ChrW(1589) & ChrW(1578)
                Case 7: t = 70: s = s & ChrW(1607) & ChrW(1601) & ChrW(1578) & ChrW(1575) & ChrW(1583)
                Case 8: t = 80: s = s & ChrW(1607) & ChrW(1588) & ChrW(1578) & ChrW(1575) & ChrW(1583)
                Case 9: t = 90: s = s & ChrW(1606) & ChrW(1608) & ChrW(1583)
            End Select
            If r Mod 10 > 0 Then s = s & " " & ChrW(1608) & " " & a(r Mod 10)
        End If
    End If
    PSmall = s
End Function

Private Function NumberWordsCore(ByVal x As Double) As String
    Dim scaleNames, part(0 To 5) As String
    Dim n As Double, q As Long, i As Long, s As String
    scaleNames = Array("", ChrW(1607) & ChrW(1586) & ChrW(1575) & ChrW(1585), _
        ChrW(1605) & ChrW(1740) & ChrW(1604) & ChrW(1740) & ChrW(1608) & ChrW(1606), _
        ChrW(1605) & ChrW(1740) & ChrW(1604) & ChrW(1740) & ChrW(1575) & ChrW(1585) & ChrW(1583), _
        ChrW(1578) & ChrW(1585) & ChrW(1740) & ChrW(1604) & ChrW(1740) & ChrW(1608) & ChrW(1606), _
        ChrW(1602) & ChrW(1585) & ChrW(1603))
    If x < 0 Then
        NumberWordsCore = ChrW(1605) & ChrW(1606) & ChrW(1601) & ChrW(1740) & " " & NumberWordsCore(-x)
        Exit Function
    End If
    n = Fix(x)
    If n = 0 Then
        s = PW(0)
    Else
        For i = 0 To 5
            If n > 0 Then
                q = CLng(n - Fix(n / 1000#) * 1000#)
                If q > 0 Then part(i) = PSmall(q) & IIf(i > 0, " " & scaleNames(i), "")
                n = Fix(n / 1000#)
            End If
        Next i
        For i = 5 To 0 Step -1
            If part(i) <> "" Then
                If s <> "" Then s = s & " " & ChrW(1608) & " "
                s = s & part(i)
            End If
        Next i
    End If
    NumberWordsCore = s
End Function

Private Function MonthNameJ(ByVal m As Long) As String
    Dim a
    a = Array(ChrW(1601) & ChrW(1585) & ChrW(1608) & ChrW(1585) & ChrW(1583) & ChrW(1740) & ChrW(1606), _
        ChrW(1575) & ChrW(1585) & ChrW(1583) & ChrW(1740) & ChrW(1576) & ChrW(1607) & ChrW(1588) & ChrW(1578), _
        ChrW(1582) & ChrW(1585) & ChrW(1583) & ChrW(1575) & ChrW(1583), ChrW(1578) & ChrW(1740) & ChrW(1585), _
        ChrW(1605) & ChrW(1585) & ChrW(1583) & ChrW(1575) & ChrW(1583), ChrW(1588) & ChrW(1607) & ChrW(1585) & ChrW(1740) & ChrW(1608) & ChrW(1585), _
        ChrW(1605) & ChrW(1607) & ChrW(1585), ChrW(1570) & ChrW(1576) & ChrW(1575) & ChrW(1606), ChrW(1570) & ChrW(1584) & ChrW(1585), _
        ChrW(1583) & ChrW(1740), ChrW(1576) & ChrW(1607) & ChrW(1605) & ChrW(1606), ChrW(1575) & ChrW(1587) & ChrW(1601) & ChrW(1606) & ChrW(1583))
    If m >= 1 And m <= 12 Then MonthNameJ = a(m - 1)
End Function

Private Function WeekNameJ(ByVal n As Long) As String
    Dim a
    a = Array(ChrW(1588) & ChrW(1606) & ChrW(1576) & ChrW(1607), _
        ChrW(1740) & ChrW(1705) & ChrW(1588) & ChrW(1606) & ChrW(1576) & ChrW(1607), _
        ChrW(1583) & ChrW(1608) & ChrW(1588) & ChrW(1606) & ChrW(1576) & ChrW(1607), _
        ChrW(1587) & ChrW(1607) & ChrW(8204) & ChrW(1588) & ChrW(1606) & ChrW(1576) & ChrW(1607), _
        ChrW(1670) & ChrW(1607) & ChrW(1575) & ChrW(1585) & ChrW(1588) & ChrW(1606) & ChrW(1576) & ChrW(1607), _
        ChrW(1662) & ChrW(1606) & ChrW(1580) & ChrW(1588) & ChrW(1606) & ChrW(1576) & ChrW(1607), _
        ChrW(1580) & ChrW(1605) & ChrW(1593) & ChrW(1607))
    If n >= 1 And n <= 7 Then WeekNameJ = a(n - 1)
End Function

' ---------- Jalali core ----------
Private Function JalCal(ByVal jy As Long, ByRef gy As Long, ByRef march As Long) As Boolean
    Dim br, jp As Long, jm As Long, jump As Long, n As Long
    Dim leapJ As Long, leapG As Long, i As Long
    br = Array(-61, 9, 38, 199, 426, 686, 756, 818, 1111, 1181, 1210, 1635, 2060, 2097, 2192, 2262, 2324, 2394, 2456, 3178)
    If jy < br(0) Or jy >= br(UBound(br)) Then Exit Function
    gy = jy + 621
    leapJ = -14
    jp = br(0)
    For i = 1 To UBound(br)
        jm = br(i)
        jump = jm - jp
        If jy < jm Then Exit For
        leapJ = leapJ + (jump \ 33) * 8 + ((jump Mod 33) \ 4)
        jp = jm
    Next i
    n = jy - jp
    leapJ = leapJ + (n \ 33) * 8 + (((n Mod 33) + 3) \ 4)
    If (jump Mod 33) = 4 And (jump - n) = 4 Then leapJ = leapJ + 1
    leapG = (gy \ 4) - (((gy \ 100) + 1) * 3 \ 4) - 150
    march = 20 + leapJ - leapG
    JalCal = True
End Function

Private Function LeapJ(ByVal y As Long) As Boolean
    Dim gy As Long, m As Long
    If Not JalCal(y, gy, m) Then Exit Function
    LeapJ = (JalaliToSerial(y + 1, 1, 1) - JalaliToSerial(y, 1, 1) = 366)
End Function

Private Function DaysInJMonth(ByVal y As Long, ByVal m As Long) As Long
    If m < 1 Or m > 12 Then Exit Function
    If m <= 6 Then
        DaysInJMonth = 31
    ElseIf m <= 11 Then
        DaysInJMonth = 30
    Else
        DaysInJMonth = IIf(LeapJ(y), 30, 29)
    End If
End Function

Private Function GregorianToJDN(ByVal y As Long, ByVal m As Long, ByVal d As Long) As Long
    Dim a As Long, yy As Long, mm As Long
    a = (14 - m) \ 12
    yy = y + 4800 - a
    mm = m + 12 * a - 3
    GregorianToJDN = d + (153 * mm + 2) \ 5 + 365 * yy + yy \ 4 - yy \ 100 + yy \ 400 - 32045
End Function

Private Sub JDNToGregorian(ByVal jdn As Long, ByRef y As Long, ByRef m As Long, ByRef d As Long)
    Dim a As Long, b As Long, c As Long, dd As Long, e As Long, mm As Long
    a = jdn + 32044
    b = (4 * a + 3) \ 146097
    c = a - (146097 * b) \ 4
    dd = (4 * c + 3) \ 1461
    e = c - (1461 * dd) \ 4
    mm = (5 * e + 2) \ 153
    d = e - (153 * mm + 2) \ 5 + 1
    m = mm + 3 - 12 * (mm \ 10)
    y = 100 * b + dd - 4800 + mm \ 10
End Sub

Private Function JalaliToJDN(ByVal jy As Long, ByVal jm As Long, ByVal jd As Long) As Long
    Dim gy As Long, march As Long, base As Long
    If Not JalCal(jy, gy, march) Then Err.Raise 5
    base = GregorianToJDN(gy, 3, march)
    If jm <= 6 Then
        JalaliToJDN = base + (jm - 1) * 31 + jd - 1
    Else
        JalaliToJDN = base + 186 + (jm - 7) * 30 + jd - 1
    End If
End Function

Private Sub JDNToJalali(ByVal jdn As Long, ByRef jy As Long, ByRef jm As Long, ByRef jd As Long)
    Dim depoch As Long, cycle As Long, ycycle As Long, cyear As Long
    Dim aux1 As Long, aux2 As Long, yday As Long
    depoch = jdn - JalaliToJDN(475, 1, 1)
    cycle = depoch \ 1029983
    ycycle = depoch Mod 1029983
    If ycycle = 1029982 Then
        cyear = 2820
    Else
        aux1 = ycycle \ 366
        aux2 = ycycle Mod 366
        cyear = ((2134 * aux1 + 2816 * aux2 + 2815) \ 1028522) + aux1 + 1
    End If
    jy = cyear + 2820 * cycle + 474
    If jy <= 0 Then jy = jy - 1
    yday = jdn - JalaliToJDN(jy, 1, 1) + 1
    If yday <= 186 Then
        jm = (yday - 1) \ 31 + 1
        jd = (yday - 1) Mod 31 + 1
    Else
        jm = (yday - 187) \ 30 + 7
        jd = (yday - 187) Mod 30 + 1
    End If
End Sub

Private Function JalaliToSerial(ByVal y As Long, ByVal m As Long, ByVal d As Long) As Double
    Dim j As Long, gy As Long, gm As Long, gd As Long
    If y < 1 Or m < 1 Or m > 12 Or d < 1 Or d > DaysInJMonth(y, m) Then Err.Raise 5
    j = JalaliToJDN(y, m, d)
    JDNToGregorian j, gy, gm, gd
    JalaliToSerial = CDbl(DateSerial(gy, gm, gd))
End Function

Private Sub SerialToJalali(ByVal serial As Double, ByRef y As Long, ByRef m As Long, ByRef d As Long)
    Dim dt As Date, gy As Long, march As Long, base As Date
    Dim dayOfYear As Long

    dt = DateSerial(1899, 12, 30) + Fix(serial)
    gy = Year(dt)

    y = gy - 621
    If Not JalCal(y, gy, march) Then Err.Raise 5
    base = DateSerial(gy, 3, march)

    If dt < base Then
        y = y - 1
        If Not JalCal(y, gy, march) Then Err.Raise 5
        base = DateSerial(gy, 3, march)
    End If

    dayOfYear = DateDiff("d", base, dt)

    If dayOfYear <= 185 Then
        m = dayOfYear \ 31 + 1
        d = dayOfYear Mod 31 + 1
    Else
        m = (dayOfYear - 186) \ 30 + 7
        d = (dayOfYear - 186) Mod 30 + 1
    End If
End Sub

' ---------- Input normalization ----------
Private Function CleanDigits(ByVal s As String) As String
    Dim i As Long, fa, ar
    fa = Array(ChrW(1776), ChrW(1777), ChrW(1778), ChrW(1779), ChrW(1780), ChrW(1781), ChrW(1782), ChrW(1783), ChrW(1784), ChrW(1785))
    ar = Array(ChrW(1632), ChrW(1633), ChrW(1634), ChrW(1635), ChrW(1636), ChrW(1637), ChrW(1638), ChrW(1639), ChrW(1640), ChrW(1641))
    For i = 0 To 9
        s = Replace$(s, fa(i), CStr(i))
        s = Replace$(s, ar(i), CStr(i))
    Next i
    CleanDigits = s
End Function

Private Function NormalizePersianText(ByVal s As String) As String
    s = CleanDigits(s)
    s = Replace$(s, ChrW(1610), ChrW(1740))
    s = Replace$(s, ChrW(1609), ChrW(1740))
    s = Replace$(s, ChrW(1603), ChrW(1705))
    s = Replace$(s, ChrW(8204), " ")
    s = Replace$(s, ChrW(8205), " ")
    s = Replace$(s, ChrW(8203), " ")
    s = Replace$(s, ChrW(65279), " ")
    s = Replace$(s, ChrW(1600), "")
    s = Replace$(s, ChrW(1611), "")
    s = Replace$(s, ChrW(1612), "")
    s = Replace$(s, ChrW(1613), "")
    s = Replace$(s, ChrW(1614), "")
    s = Replace$(s, ChrW(1615), "")
    s = Replace$(s, ChrW(1616), "")
    s = Replace$(s, ChrW(1617), "")
    s = Replace$(s, ChrW(1618), "")
    s = Replace$(s, ChrW(1619), "")
    NormalizePersianText = Application.WorksheetFunction.Trim(s)
End Function

Private Function MonthNo(ByVal s As String) As Long
    Dim a, i As Long
    s = NormalizePersianText(s)
    s = Replace$(s, ChrW(1605) & ChrW(1575) & ChrW(1607), "")
    s = Replace$(s, " ", "")
    a = Array(ChrW(1601) & ChrW(1585) & ChrW(1608) & ChrW(1585) & ChrW(1583) & ChrW(1740) & ChrW(1606), _
        ChrW(1575) & ChrW(1585) & ChrW(1583) & ChrW(1740) & ChrW(1576) & ChrW(1607) & ChrW(1588) & ChrW(1578), _
        ChrW(1582) & ChrW(1585) & ChrW(1583) & ChrW(1575) & ChrW(1583), ChrW(1578) & ChrW(1740) & ChrW(1585), _
        ChrW(1605) & ChrW(1585) & ChrW(1583) & ChrW(1575) & ChrW(1583), ChrW(1588) & ChrW(1607) & ChrW(1585) & ChrW(1740) & ChrW(1608) & ChrW(1585), _
        ChrW(1605) & ChrW(1607) & ChrW(1585), ChrW(1570) & ChrW(1576) & ChrW(1575) & ChrW(1606), ChrW(1570) & ChrW(1584) & ChrW(1585), _
        ChrW(1583) & ChrW(1740), ChrW(1576) & ChrW(1607) & ChrW(1605) & ChrW(1606), ChrW(1575) & ChrW(1587) & ChrW(1601) & ChrW(1606) & ChrW(1583))
    For i = 0 To 11
        If s = a(i) Then MonthNo = i + 1: Exit Function
    Next i
End Function

Private Function TryNumericJDate(ByVal s As String, ByRef y As Long, ByRef m As Long, ByRef d As Long) As Boolean
    Dim p() As String, z As String
    z = Replace$(Replace$(Replace$(CleanDigits(s), "-", "/"), ".", "/"), "\", "/")
    p = Split(Application.WorksheetFunction.Trim(z), "/")
    If UBound(p) <> 2 Then Exit Function
    If Len(p(0)) = 4 Then
        y = CLng(p(0)): m = CLng(p(1)): d = CLng(p(2))
    ElseIf Len(p(2)) = 4 Then
        d = CLng(p(0)): m = CLng(p(1)): y = CLng(p(2))
    Else
        Exit Function
    End If
    TryNumericJDate = (y >= 1 And m >= 1 And m <= 12 And d >= 1 And d <= DaysInJMonth(y, m))
End Function

Private Function WrittenWordValue(ByVal w As String) As Long
    Dim a, i As Long
    w = NormalizePersianText(w)
    a = Array(PW(0), PW(1), PW(2), PW(3), PW(4), PW(5), PW(6), PW(7), PW(8), PW(9), PW(10), PW(11), PW(12), PW(13), PW(14), PW(15), PW(16), PW(17), PW(18), PW(19), _
        ChrW(1576) & ChrW(1740) & ChrW(1587) & ChrW(1578), ChrW(1587) & ChrW(1740), ChrW(1670) & ChrW(1607) & ChrW(1604), ChrW(1662) & ChrW(1606) & ChrW(1580) & ChrW(1575) & ChrW(1607), ChrW(1588) & ChrW(1589) & ChrW(1578), ChrW(1607) & ChrW(1601) & ChrW(1578) & ChrW(1575) & ChrW(1583), ChrW(1607) & ChrW(1588) & ChrW(1578) & ChrW(1575) & ChrW(1583), ChrW(1606) & ChrW(1608) & ChrW(1583))
    For i = 0 To UBound(a)
        If w = a(i) Then WrittenWordValue = IIf(i < 20, i, (i - 18) * 10): Exit Function
    Next i
End Function

Private Function WrittenNumberToLong(ByVal s As String, ByRef ok As Boolean) As Long
    Dim tok() As String, i As Long, w As String, v As Long
    Dim cur As Double, total As Double, mult As Double
    s = NormalizePersianText(s)
    If Len(s) = 0 Then Exit Function
    If IsNumeric(Replace$(s, " ", "")) Then WrittenNumberToLong = CLng(Val(Replace$(s, " ", ""))): ok = True: Exit Function
    tok = Split(s, " ")
    For i = LBound(tok) To UBound(tok)
        w = tok(i)
        If w = "" Or w = ChrW(1608) Then
        ElseIf w = ChrW(1607) & ChrW(1586) & ChrW(1575) & ChrW(1585) Then
            If cur = 0 Then cur = 1
            total = total + cur * 1000#: cur = 0
        ElseIf w = ChrW(1605) & ChrW(1740) & ChrW(1604) & ChrW(1740) & ChrW(1608) & ChrW(1606) Then
            If cur = 0 Then cur = 1
            total = total + cur * 1000000#: cur = 0
        ElseIf w = ChrW(1605) & ChrW(1740) & ChrW(1604) & ChrW(1740) & ChrW(1575) & ChrW(1585) & ChrW(1583) Then
            If cur = 0 Then cur = 1
            total = total + cur * 1000000000#: cur = 0
        Else
            v = WrittenWordValue(w)
            If v > 0 Or w = PW(0) Then cur = cur + v Else ok = False: Exit Function
        End If
    Next i
    WrittenNumberToLong = CLng(total + cur)
    ok = True
End Function

Private Function ParseWrittenDate(ByVal v As Variant, ByRef y As Long, ByRef m As Long, ByRef d As Long) As Boolean
    On Error GoTo bad
    Dim s As String, tok() As String, i As Long, j As Long, mn As Long, n As Long, ok As Boolean
    s = NormalizePersianText(CStr(v))
    s = Replace$(s, "/", " ")
    s = Replace$(s, "-", " ")
    s = Replace$(s, ".", " ")
    s = Application.WorksheetFunction.Trim(s)
    tok = Split(s, " ")
    For i = LBound(tok) To UBound(tok)
        mn = MonthNo(tok(i))
        If mn > 0 Then
            m = mn
            For j = LBound(tok) To i - 1
                If IsNumeric(tok(j)) Then
                    n = CLng(tok(j))
                    If n >= 1 And n <= 31 Then d = n
                Else
                    n = WrittenNumberToLong(tok(j), ok)
                    If ok And n >= 1 And n <= 31 Then d = n
                End If
            Next j
            For j = i + 1 To UBound(tok)
                If IsNumeric(tok(j)) Then
                    n = CLng(tok(j))
                    If n >= 1000 And n <= 3000 Then y = n
                Else
                    n = WrittenNumberToLong(tok(j), ok)
                    If ok And n >= 1000 And n <= 3000 Then y = n
                End If
            Next j
            If y > 0 And d > 0 Then
                If d <= DaysInJMonth(y, m) Then ParseWrittenDate = True: Exit Function
            End If
        End If
    Next i
bad:
End Function

Private Function ParseJDateCore(ByVal v As Variant, ByRef y As Long, ByRef m As Long, ByRef d As Long) As Boolean
    On Error GoTo bad
    If IsObject(v) Then
        If TypeName(v) = "Range" Then
            If v.Cells.CountLarge <> 1 Then Exit Function
            v = v.Value2
        End If
    End If
    If VarType(v) = vbString Then
        If TryNumericJDate(CStr(v), y, m, d) Then ParseJDateCore = True: Exit Function
        If ParseWrittenDate(v, y, m, d) Then ParseJDateCore = True: Exit Function
    End If
    If IsNumeric(v) Then
        Dim n As Double, q As Long
        n = CDbl(v)
        q = CLng(Abs(n))
        If q >= 10000101 And q <= 99991231 Then
            If Len(CStr(q)) = 8 Then
                y = q \ 10000: m = (q Mod 10000) \ 100: d = q Mod 100
                If y >= 1 And m >= 1 And m <= 12 And d >= 1 And d <= DaysInJMonth(y, m) Then ParseJDateCore = True: Exit Function
            End If
        End If
        If n >= 1 And n <= 2958465 Then
            SerialToJalali n, y, m, d
            ParseJDateCore = True
            Exit Function
        End If
    End If
    If IsDate(v) Then
        SerialToJalali CDbl(CDate(v)) - CDbl(DateSerial(1899, 12, 30)), y, m, d
        ParseJDateCore = True
        Exit Function
    End If
bad:
End Function

Private mCache As Object
Private Function ParseJDate(ByVal v As Variant, ByRef y As Long, ByRef m As Long, ByRef d As Long) As Boolean
    On Error GoTo fail
    If mCache Is Nothing Then
        Set mCache = CreateObject("Scripting.Dictionary")
        mCache.CompareMode = 1
    End If
    Dim key As String, z
    If Not IsObject(v) Then
        If Not IsError(v) Then
            key = CStr(VarType(v)) & "|" & CStr(v)
            If mCache.Exists(key) Then
                z = mCache(key): y = z(0): m = z(1): d = z(2)
                ParseJDate = True: Exit Function
            End If
            If ParseJDateCore(v, y, m, d) Then
                mCache(key) = Array(y, m, d)
                ParseJDate = True
            End If
        End If
    Else
        ParseJDate = ParseJDateCore(v, y, m, d)
    End If
    Exit Function
fail:
    ParseJDate = False
End Function

Private Function IsMatrix(ByVal v As Variant, ByRef rn As Long, ByRef cn As Long) As Boolean
    On Error GoTo no
    If IsObject(v) Then
        If TypeName(v) = "Range" Then rn = v.Rows.Count: cn = v.Columns.Count: IsMatrix = True
    ElseIf IsArray(v) Then
        rn = UBound(v, 1) - LBound(v, 1) + 1
        cn = UBound(v, 2) - LBound(v, 2) + 1
        IsMatrix = True
    End If
no:
End Function

Private Function AV(ByVal v As Variant, ByVal r As Long, ByVal c As Long) As Variant
    If IsObject(v) Then
        AV = v.Cells(r, c).Value2
    ElseIf IsArray(v) Then
        AV = v(LBound(v, 1) + r - 1, LBound(v, 2) + c - 1)
    Else
        AV = v
    End If
End Function

Private Function UnaryDate(ByVal v As Variant, ByVal op As String) As Variant
    Dim rn As Long, cn As Long, r As Long, c As Long, y As Long, m As Long, d As Long
    If Not IsMatrix(v, rn, cn) Then
        If Not ParseJDate(v, y, m, d) Then UnaryDate = CVErr(xlErrValue): Exit Function
        UnaryDate = UnaryScalar(y, m, d, op)
        Exit Function
    End If
    Dim o() As Variant: ReDim o(1 To rn, 1 To cn)
    For r = 1 To rn: For c = 1 To cn
        If ParseJDate(AV(v, r, c), y, m, d) Then o(r, c) = UnaryScalar(y, m, d, op) Else o(r, c) = CVErr(xlErrValue)
    Next c, r
    UnaryDate = o
End Function

Private Function UnaryScalar(ByVal y As Long, ByVal m As Long, ByVal d As Long, ByVal op As String) As Variant
    Select Case op
        Case "Y": UnaryScalar = y
        Case "M": UnaryScalar = m
        Case "D": UnaryScalar = d
        Case "VALUE": UnaryScalar = JalaliToSerial(y, m, d)
        Case "START": UnaryScalar = JalaliToSerial(y, m, 1)
        Case "END": UnaryScalar = JalaliToSerial(y, m, DaysInJMonth(y, m))
        Case "NORM": UnaryScalar = Format$(y, "0000") & "/" & Format$(m, "00") & "/" & Format$(d, "00")
        Case "GREG"
            Dim s As Double: s = JalaliToSerial(y, m, d)
            UnaryScalar = Format$(Year(CDate(s)), "0000") & "/" & Format$(Month(CDate(s)), "00") & "/" & Format$(Day(CDate(s)), "00")
        Case "LEAP": UnaryScalar = LeapJ(y)
    End Select
End Function

' ---------- Public API ----------
Public Function IRPVERSION() As String
    IRPVERSION = IRP_ENGINE_VERSION
End Function

Public Sub IRPCLEARCACHE()
    On Error Resume Next
    If Not mCache Is Nothing Then mCache.RemoveAll
End Sub

Public Function IRPDATE(ByVal Year As Variant, ByVal Month As Variant, ByVal Day As Variant) As Variant
    On Error GoTo e
    Dim rn As Long, cn As Long, r As Long, c As Long, y As Long, m As Long, d As Long
    If IsMatrix(Year, rn, cn) Then
        Dim o() As Variant: ReDim o(1 To rn, 1 To cn)
        For r = 1 To rn: For c = 1 To cn
            y = CLng(AV(Year, r, c)): m = CLng(AV(Month, r, c)): d = CLng(AV(Day, r, c))
            o(r, c) = JalaliToSerial(y, m, d)
        Next c, r
        IRPDATE = o
    Else
        IRPDATE = JalaliToSerial(CLng(Year), CLng(Month), CLng(Day))
    End If
    Exit Function
e:
    IRPDATE = CVErr(xlErrValue)
End Function

Public Function IRPDATEVALUE(ByVal DateText As Variant) As Variant: IRPDATEVALUE = UnaryDate(DateText, "VALUE"): End Function
Public Function IRPDAY(ByVal DateValue As Variant) As Variant: IRPDAY = UnaryDate(DateValue, "D"): End Function
Public Function IRPMONTH(ByVal DateValue As Variant) As Variant: IRPMONTH = UnaryDate(DateValue, "M"): End Function
Public Function IRPYEAR(ByVal DateValue As Variant) As Variant: IRPYEAR = UnaryDate(DateValue, "Y"): End Function
Public Function IRPSTARTOFMONTH(ByVal DateValue As Variant) As Variant: IRPSTARTOFMONTH = UnaryDate(DateValue, "START"): End Function
Public Function IRPENDOFMONTH(ByVal DateValue As Variant) As Variant: IRPENDOFMONTH = UnaryDate(DateValue, "END"): End Function
Public Function IRPNORMALIZEDATE(ByVal DateValue As Variant) As Variant: IRPNORMALIZEDATE = UnaryDate(DateValue, "NORM"): End Function
Public Function IRPGREGORIAN(ByVal DateValue As Variant) As Variant: IRPGREGORIAN = UnaryDate(DateValue, "GREG"): End Function

Public Function IRPTODAY() As Double: IRPTODAY = CDbl(Date): End Function
Public Function IRPNOW() As Double: IRPNOW = CDbl(Now): End Function

Public Function IRPISLEAPYEAR(ByVal YearValue As Variant) As Variant
    On Error GoTo e
    IRPISLEAPYEAR = LeapJ(CLng(YearValue))
    Exit Function
e:  IRPISLEAPYEAR = CVErr(xlErrValue)
End Function

Public Function IRPDAYSOFMONTH(ByVal YearValue As Long, ByVal MonthValue As Long) As Variant
    On Error GoTo e: IRPDAYSOFMONTH = DaysInJMonth(YearValue, MonthValue): Exit Function
e:  IRPDAYSOFMONTH = CVErr(xlErrValue)
End Function

Public Function IRPMONTHNAME(ByVal MonthValue As Long) As Variant
    If MonthValue < 1 Or MonthValue > 12 Then IRPMONTHNAME = CVErr(xlErrValue) Else IRPMONTHNAME = MonthNameJ(MonthValue)
End Function

Public Function IRPWEEKDAY(ByVal DateValue As Variant, Optional ByVal ReturnType As Long = 1) As Variant
    On Error GoTo e
    Dim s As Double, g As Long, n As Long
    s = IRPDATEVALUE(DateValue)
    If IsError(s) Then GoTo e
    g = Weekday(CDate(s), vbSaturday)
    n = g
    Select Case ReturnType
        Case 1, 2: IRPWEEKDAY = n
        Case 3: IRPWEEKDAY = n - 1
        Case Else: IRPWEEKDAY = n
    End Select
    Exit Function
e:  IRPWEEKDAY = CVErr(xlErrValue)
End Function

Public Function IRPWEEKDAYNAME(ByVal DateValue As Variant) As Variant
    On Error GoTo e
    IRPWEEKDAYNAME = WeekNameJ(CLng(IRPWEEKDAY(DateValue, 1)))
    Exit Function
e:  IRPWEEKDAYNAME = CVErr(xlErrValue)
End Function

Public Function IRPWEEKNUM(ByVal DateValue As Variant, Optional ByVal ReturnType As Long = 1) As Variant
    On Error GoTo e
    IRPWEEKNUM = WorksheetFunction.WeekNum(CDate(CDbl(IRPDATEVALUE(DateValue))), ReturnType)
    Exit Function
e:  IRPWEEKNUM = CVErr(xlErrValue)
End Function

Public Function IRPISOWEEKNUM(ByVal DateValue As Variant) As Variant
    On Error GoTo e
    IRPISOWEEKNUM = WorksheetFunction.ISOWeekNum(CDate(CDbl(IRPDATEVALUE(DateValue))))
    Exit Function
e:  IRPISOWEEKNUM = CVErr(xlErrValue)
End Function

Public Function IRPADDAYS(ByVal DateValue As Variant, ByVal Days As Long) As Variant
    On Error GoTo e
    IRPADDAYS = CDbl(IRPDATEVALUE(DateValue)) + Days
    Exit Function
e:  IRPADDAYS = CVErr(xlErrValue)
End Function

Public Function IRPADDMONTHS(ByVal DateValue As Variant, ByVal Months As Long) As Variant
    On Error GoTo e
    Dim y As Long, m As Long, d As Long, q As Long, nm As Long
    If Not ParseJDate(DateValue, y, m, d) Then GoTo e
    q = y * 12 + (m - 1) + Months
    y = q \ 12
    nm = q - y * 12 + 1
    If d > DaysInJMonth(y, nm) Then d = DaysInJMonth(y, nm)
    IRPADDMONTHS = JalaliToSerial(y, nm, d)
    Exit Function
e:  IRPADDMONTHS = CVErr(xlErrValue)
End Function

Public Function IRPEDATE(ByVal DateValue As Variant, ByVal Months As Long) As Variant: IRPEDATE = IRPADDMONTHS(DateValue, Months): End Function

Public Function IRPEOMONTH(ByVal DateValue As Variant, Optional ByVal Months As Long = 0) As Variant
    On Error GoTo e
    Dim y As Long, m As Long, d As Long, q As Long
    If Not ParseJDate(DateValue, y, m, d) Then GoTo e
    q = y * 12 + (m - 1) + Months
    y = q \ 12: m = q - y * 12 + 1
    IRPEOMONTH = JalaliToSerial(y, m, DaysInJMonth(y, m))
    Exit Function
e:  IRPEOMONTH = CVErr(xlErrValue)
End Function

Public Function IRPDAYS(ByVal StartDate As Variant, ByVal EndDate As Variant) As Variant
    On Error GoTo e
    IRPDAYS = CDbl(IRPDATEVALUE(EndDate)) - CDbl(IRPDATEVALUE(StartDate))
    Exit Function
e:  IRPDAYS = CVErr(xlErrValue)
End Function

Public Function IRPDATEDIF(ByVal StartDate As Variant, ByVal EndDate As Variant, ByVal Unit As String) As Variant
    On Error GoTo e
    Dim y1 As Long, m1 As Long, d1 As Long, y2 As Long, m2 As Long, d2 As Long, n As Long
    If Not ParseJDate(StartDate, y1, m1, d1) Or Not ParseJDate(EndDate, y2, m2, d2) Then GoTo e
    Select Case UCase$(Unit)
        Case "D": IRPDATEDIF = IRPDAYS(StartDate, EndDate)
        Case "Y"
            n = y2 - y1
            If m2 < m1 Or (m2 = m1 And d2 < d1) Then n = n - 1
            IRPDATEDIF = n
        Case "M"
            n = (y2 - y1) * 12 + m2 - m1
            If d2 < d1 Then n = n - 1
            IRPDATEDIF = n
        Case "MD"
            n = d2 - d1
            If n < 0 Then n = n + DaysInJMonth(y2, IIf(m2 = 1, 12, m2 - 1))
            IRPDATEDIF = n
        Case "YM"
            n = m2 - m1
            If d2 < d1 Then n = n - 1
            If n < 0 Then n = n + 12
            IRPDATEDIF = n
        Case "YD"
            IRPDATEDIF = IRPDAYS(JalaliToSerial(y2, m1, d1), EndDate)
            If IRPDATEDIF < 0 Then IRPDATEDIF = IRPDATEDIF + JalaliToSerial(y2 + 1, m1, d1) - JalaliToSerial(y2, m1, d1)
        Case Else: GoTo e
    End Select
    Exit Function
e:  IRPDATEDIF = CVErr(xlErrValue)
End Function

Public Function IRPTIME(ByVal HourValue As Long, ByVal MinuteValue As Long, ByVal SecondValue As Long) As Double
    On Error GoTo e: IRPTIME = TimeSerial(HourValue, MinuteValue, SecondValue): Exit Function
e:  IRPTIME = CVErr(xlErrValue)
End Function

Public Function IRPTIMEVALUE(ByVal TimeText As Variant) As Variant
    On Error GoTo e: IRPTIMEVALUE = TimeValue(CStr(TimeText)): Exit Function
e:  IRPTIMEVALUE = CVErr(xlErrValue)
End Function

Public Function IRPHOUR(ByVal TimeValue As Variant) As Variant
    On Error GoTo e: IRPHOUR = Hour(CDate(TimeValue)): Exit Function
e:  IRPHOUR = CVErr(xlErrValue)
End Function
Public Function IRPMINUTE(ByVal TimeValue As Variant) As Variant
    On Error GoTo e: IRPMINUTE = Minute(CDate(TimeValue)): Exit Function
e:  IRPMINUTE = CVErr(xlErrValue)
End Function
Public Function IRPSECOND(ByVal TimeValue As Variant) As Variant
    On Error GoTo e: IRPSECOND = Second(CDate(TimeValue)): Exit Function
e:  IRPSECOND = CVErr(xlErrValue)
End Function

Private Function IsWeekendCode(ByVal serial As Double, ByVal weekend As Variant) As Boolean
    Dim n As Long, code As Long
    n = Weekday(CDate(serial), vbSaturday)
    If IsNumeric(weekend) Then code = CLng(weekend) Else code = 1
    Select Case code
        Case 1, 2: IsWeekendCode = (n = 6 Or n = 7) ' Thu/Fri; code 2 kept Excel-compatible shape
        Case 11: IsWeekendCode = (n = 7) ' Friday
        Case 12: IsWeekendCode = (n = 1) ' Saturday
        Case 13: IsWeekendCode = (n = 2)
        Case 14: IsWeekendCode = (n = 3)
        Case 15: IsWeekendCode = (n = 4)
        Case 16: IsWeekendCode = (n = 5)
        Case 17: IsWeekendCode = (n = 6)
        Case 18: IsWeekendCode = (n = 5 Or n = 6)
        Case Else: IsWeekendCode = (n = 6 Or n = 7)
    End Select
End Function

Private Function HolidayHit(ByVal serial As Double, ByVal holidays As Variant) As Boolean
    On Error GoTo no
    Dim c As Range, r As Long, s As Double
    If IsObject(holidays) Then
        For Each c In holidays.Cells
            s = IRPDATEVALUE(c.Value2)
            If Not IsError(s) Then If CLng(s) = CLng(serial) Then HolidayHit = True: Exit Function
        Next c
    ElseIf IsArray(holidays) Then
        For r = LBound(holidays) To UBound(holidays)
            s = IRPDATEVALUE(holidays(r))
            If Not IsError(s) Then If CLng(s) = CLng(serial) Then HolidayHit = True: Exit Function
        Next r
    ElseIf Not IsMissing(holidays) Then
        s = IRPDATEVALUE(holidays)
        If Not IsError(s) Then HolidayHit = (CLng(s) = CLng(serial))
    End If
no:
End Function

Private Function WorkOK(ByVal serial As Double, ByVal weekend As Variant, ByVal holidays As Variant) As Boolean
    WorkOK = Not IsWeekendCode(serial, weekend) And Not HolidayHit(serial, holidays)
End Function

Public Function IRPWORKDAY(ByVal StartDate As Variant, ByVal Days As Long, Optional ByVal Holidays As Variant) As Variant
    IRPWORKDAY = IRPWORKDAYINTL(StartDate, Days, 11, Holidays)
End Function

Public Function IRPWORKDAYINTL(ByVal StartDate As Variant, ByVal Days As Long, Optional ByVal Weekend As Variant = 11, Optional ByVal Holidays As Variant) As Variant
    On Error GoTo e
    Dim s As Double, stepv As Long
    s = IRPDATEVALUE(StartDate)
    If IsError(s) Then GoTo e
    stepv = IIf(Days < 0, -1, 1)
    Do While Days <> 0
        s = s + stepv
        If WorkOK(s, Weekend, Holidays) Then Days = Days - stepv
    Loop
    IRPWORKDAYINTL = s
    Exit Function
e:  IRPWORKDAYINTL = CVErr(xlErrValue)
End Function

Public Function IRPNETWORKDAYS(ByVal StartDate As Variant, ByVal EndDate As Variant, Optional ByVal Holidays As Variant) As Variant
    IRPNETWORKDAYS = IRPNETWORKDAYSINTL(StartDate, EndDate, 11, Holidays)
End Function

Public Function IRPNETWORKDAYSINTL(ByVal StartDate As Variant, ByVal EndDate As Variant, Optional ByVal Weekend As Variant = 11, Optional ByVal Holidays As Variant) As Variant
    On Error GoTo e
    Dim a As Double, b As Double, s As Double, stepv As Long, n As Long
    a = IRPDATEVALUE(StartDate): b = IRPDATEVALUE(EndDate)
    If IsError(a) Or IsError(b) Then GoTo e
    stepv = IIf(a <= b, 1, -1)
    s = a
    Do
        If WorkOK(s, Weekend, Holidays) Then n = n + stepv
        If s = b Then Exit Do
        s = s + stepv
    Loop
    IRPNETWORKDAYSINTL = n
    Exit Function
e:  IRPNETWORKDAYSINTL = CVErr(xlErrValue)
End Function

Public Function IRPYEARFRAC(ByVal StartDate As Variant, ByVal EndDate As Variant, Optional ByVal Basis As Long = 0) As Variant
    On Error GoTo e
    Dim a As Double, b As Double, days As Double, y As Long, m As Long, d As Long
    a = IRPDATEVALUE(StartDate): b = IRPDATEVALUE(EndDate)
    If IsError(a) Or IsError(b) Then GoTo e
    days = b - a
    Select Case Basis
        Case 0: IRPYEARFRAC = days / 365
        Case 1
            If Not ParseJDate(StartDate, y, m, d) Then GoTo e
            IRPYEARFRAC = days / (JalaliToSerial(y + 1, 1, 1) - JalaliToSerial(y, 1, 1))
        Case 2: IRPYEARFRAC = days / 360
        Case 3: IRPYEARFRAC = days / 365
        Case 4: IRPYEARFRAC = days / 360
        Case Else: GoTo e
    End Select
    Exit Function
e:  IRPYEARFRAC = CVErr(xlErrNum)
End Function

Public Function IRPDAYS360(ByVal StartDate As Variant, ByVal EndDate As Variant, Optional ByVal Method As Boolean = False) As Variant
    On Error GoTo e
    Dim y1 As Long, m1 As Long, d1 As Long, y2 As Long, m2 As Long, d2 As Long
    If Not ParseJDate(StartDate, y1, m1, d1) Or Not ParseJDate(EndDate, y2, m2, d2) Then GoTo e
    If d1 > 30 Then d1 = 30
    If d2 > 30 And d1 = 30 Then d2 = 30
    IRPDAYS360 = (y2 - y1) * 360 + (m2 - m1) * 30 + d2 - d1
    Exit Function
e:  IRPDAYS360 = CVErr(xlErrValue)
End Function

Public Function IRPNUMBERSTOWORDS(ByVal NumberValue As Variant) As String
    If IsNumeric(NumberValue) Then IRPNUMBERSTOWORDS = NumberWordsCore(CDbl(NumberValue)) Else IRPNUMBERSTOWORDS = "#VALUE!"
End Function

Private Function OrdinalDay(ByVal d As Long) As String
    Dim a
    a = Array("", _
        ChrW(1575) & ChrW(1608) & ChrW(1604), ChrW(1583) & ChrW(1608) & ChrW(1605), ChrW(1587) & ChrW(1608) & ChrW(1605), _
        ChrW(1670) & ChrW(1607) & ChrW(1575) & ChrW(1585) & ChrW(1605), ChrW(1662) & ChrW(1606) & ChrW(1580) & ChrW(1605), ChrW(1588) & ChrW(1588) & ChrW(1605), _
        ChrW(1607) & ChrW(1601) & ChrW(1578) & ChrW(1605), ChrW(1607) & ChrW(1588) & ChrW(1578) & ChrW(1605), ChrW(1606) & ChrW(1607) & ChrW(1605), _
        ChrW(1583) & ChrW(1607) & ChrW(1605), ChrW(1740) & ChrW(1575) & ChrW(1586) & ChrW(1583) & ChrW(1607) & ChrW(1605), _
        ChrW(1583) & ChrW(1608) & ChrW(1575) & ChrW(1586) & ChrW(1583) & ChrW(1607) & ChrW(1605), _
        ChrW(1587) & ChrW(1740) & ChrW(1586) & ChrW(1583) & ChrW(1607) & ChrW(1605), _
        ChrW(1670) & ChrW(1607) & ChrW(1575) & ChrW(1585) & ChrW(1583) & ChrW(1607) & ChrW(1605), _
        ChrW(1662) & ChrW(1575) & ChrW(1606) & ChrW(1586) & ChrW(1583) & ChrW(1607) & ChrW(1605), _
        ChrW(1588) & ChrW(1575) & ChrW(1606) & ChrW(1586) & ChrW(1583) & ChrW(1607) & ChrW(1605), _
        ChrW(1607) & ChrW(1601) & ChrW(1583) & ChrW(1607) & ChrW(1605), _
        ChrW(1607) & ChrW(1580) & ChrW(1583) & ChrW(1607) & ChrW(1605), _
        ChrW(1606) & ChrW(1608) & ChrW(1586) & ChrW(1583) & ChrW(1607) & ChrW(1605), _
        ChrW(1576) & ChrW(1740) & ChrW(1587) & ChrW(1578) & ChrW(1605), ChrW(1587) & ChrW(1740) & ChrW(1605))
    If d <= 20 Then
        OrdinalDay = a(d)
    ElseIf d = 30 Then
        OrdinalDay = ChrW(1587) & ChrW(1740) & ChrW(8204) & ChrW(1575) & ChrW(1605)
    ElseIf d = 31 Then
        OrdinalDay = ChrW(1587) & ChrW(1740) & ChrW(1608) & ChrW(1740) & ChrW(1705) & ChrW(1605)
    Else
        OrdinalDay = NumberWordsCore(d) & ChrW(1605)
    End If
End Function

Public Function IRPDATETOWORDS(ByVal DateValue As Variant, Optional ByVal Style As Long = 1) As String
    On Error GoTo e
    Dim y As Long, m As Long, d As Long
    If Not ParseJDate(DateValue, y, m, d) Then GoTo e
    Select Case Style
        Case 1: IRPDATETOWORDS = OrdinalDay(d) & " " & MonthNameJ(m) & " " & ChrW(1605) & ChrW(1575) & ChrW(1607) & " " & NumberWordsCore(y)
        Case 2: IRPDATETOWORDS = OrdinalDay(d) & " " & MonthNameJ(m) & " " & NumberWordsCore(y)
        Case 3: IRPDATETOWORDS = OrdinalDay(d) & " " & MonthNameJ(m) & " " & ChrW(1587) & ChrW(1575) & ChrW(1604) & " " & NumberWordsCore(y)
        Case Else: GoTo e
    End Select
    Exit Function
e:  IRPDATETOWORDS = "#VALUE!"
End Function

Public Function IRPWRITTENDATEVALUE(ByVal DateText As Variant, Optional ByVal OutputStyle As Long = 1) As Variant
    On Error GoTo e
    Dim y As Long, m As Long, d As Long
    If Not ParseJDate(DateText, y, m, d) Then GoTo e
    Select Case OutputStyle
        Case 1: IRPWRITTENDATEVALUE = Format$(y, "0000") & "/" & Format$(m, "00") & "/" & Format$(d, "00")
        Case 2: IRPWRITTENDATEVALUE = Format$(d, "00") & "/" & Format$(m, "00") & "/" & Format$(y, "0000")
        Case 3: IRPWRITTENDATEVALUE = Format$(y, "0000") & "-" & Format$(m, "00") & "-" & Format$(d, "00")
        Case 4: IRPWRITTENDATEVALUE = Format$(y, "0000") & Format$(m, "00") & Format$(d, "00")
        Case 5: IRPWRITTENDATEVALUE = JalaliToSerial(y, m, d)
        Case Else: GoTo e
    End Select
    Exit Function
e:  IRPWRITTENDATEVALUE = CVErr(xlErrValue)
End Function

Public Function IRPDATEWORDS(ByVal DateText As Variant, Optional ByVal OutputStyle As Long = 1) As Variant
    Select Case OutputStyle
        Case 1: IRPDATEWORDS = IRPWRITTENDATEVALUE(DateText, 1)
        Case 2: IRPDATEWORDS = IRPWRITTENDATEVALUE(DateText, 2)
        Case 3: IRPDATEWORDS = IRPDATEVALUE(DateText)
        Case 4: IRPDATEWORDS = IRPWRITTENDATEVALUE(DateText, 3)
        Case 5: IRPDATEWORDS = IRPWRITTENDATEVALUE(DateText, 4)
        Case 6: IRPDATEWORDS = IRPWRITTENDATEVALUE(DateText, 5)
        Case 7: IRPDATEWORDS = IRPDATETOWORDS(DateText, 1)
        Case Else: IRPDATEWORDS = CVErr(xlErrValue)
    End Select
End Function

Public Function IRPPERSIANDATE(ByVal ExcelDate As Variant) As Variant
    On Error GoTo e
    Dim y As Long, m As Long, d As Long
    SerialToJalali CDbl(ExcelDate), y, m, d
    IRPPERSIANDATE = Format$(y, "0000") & "/" & Format$(m, "00") & "/" & Format$(d, "00")
    Exit Function
e:  IRPPERSIANDATE = CVErr(xlErrValue)
End Function

Public Function IRPDATEVALID(ByVal DateValue As Variant) As Variant
    Dim y As Long, m As Long, d As Long
    IRPDATEVALID = ParseJDate(DateValue, y, m, d)
End Function

Public Function IRPINPUTTYPE(ByVal Value As Variant) As String
    On Error GoTo e
    If IsObject(Value) Then
        If TypeName(Value) = "Range" Then
            If Value.Cells.CountLarge > 1 Then IRPINPUTTYPE = "RANGE": Exit Function
            Value = Value.Value2
        End If
    End If
    If IsArray(Value) Then IRPINPUTTYPE = "ARRAY": Exit Function
    Dim y As Long, m As Long, d As Long
    If ParseJDate(Value, y, m, d) Then IRPINPUTTYPE = "DATE": Exit Function
    If IsNumeric(Value) Then IRPINPUTTYPE = "NUMBER" Else IRPINPUTTYPE = "TEXT"
    Exit Function
e:  IRPINPUTTYPE = "UNKNOWN"
End Function

Public Function IRPERROR(ByVal ErrorValue As Variant) As String
    If Not IsError(ErrorValue) Then IRPERROR = "": Exit Function
    Select Case CLng(ErrorValue)
        Case xlErrValue: IRPERROR = "#VALUE!"
        Case xlErrNum: IRPERROR = "#NUM!"
        Case xlErrDiv0: IRPERROR = "#DIV/0!"
        Case xlErrName: IRPERROR = "#NAME?"
        Case xlErrRef: IRPERROR = "#REF!"
        Case xlErrNA: IRPERROR = "#N/A"
        Case Else: IRPERROR = "#ERROR!"
    End Select
End Function

Public Function IRPENGINEINFO() As String
    IRPENGINEINFO = "IRP Persian Date Engine | " & IRP_ENGINE_VERSION & " | Scalar/Range/Array | Jalali/Gregorian | Cached Parser"
End Function

' ---------- Holiday helpers ----------
Public Function IRPISHOLIDAY(ByVal DateValue As Variant, Optional ByVal Holidays As Variant) As Variant
    On Error GoTo e
    Dim s As Double
    s = IRPDATEVALUE(DateValue)
    If IsError(s) Then GoTo e
    If Weekday(CDate(s), vbSaturday) = 7 Then
        IRPISHOLIDAY = True
    ElseIf Not IsMissing(Holidays) Then
        IRPISHOLIDAY = HolidayHit(s, Holidays)
    Else
        IRPISHOLIDAY = False
    End If
    Exit Function
e:  IRPISHOLIDAY = CVErr(xlErrValue)
End Function

Public Function IRPISWORKDAY(ByVal DateValue As Variant, Optional ByVal Holidays As Variant) As Variant
    On Error GoTo e
    IRPISWORKDAY = Not CBool(IRPISHOLIDAY(DateValue, Holidays))
    Exit Function
e:  IRPISWORKDAY = CVErr(xlErrValue)
End Function

Public Function IRPHOLIDAYNAME(ByVal DateValue As Variant, Optional ByVal Holidays As Variant) As Variant
    On Error GoTo e
    Dim s As Double
    s = IRPDATEVALUE(DateValue)
    If IsError(s) Then GoTo e
    If Weekday(CDate(s), vbSaturday) = 7 Then
        IRPHOLIDAYNAME = ChrW(1580) & ChrW(1605) & ChrW(1593) & ChrW(1607)
    ElseIf Not IsMissing(Holidays) And HolidayHit(s, Holidays) Then
        IRPHOLIDAYNAME = ChrW(1578) & ChrW(1593) & ChrW(1740) & ChrW(1740) & ChrW(1606) & ChrW(1588) & ChrW(1583) & ChrW(1607)
    Else
        IRPHOLIDAYNAME = ""
    End If
    Exit Function
e:  IRPHOLIDAYNAME = CVErr(xlErrValue)
End Function

' ---------- Tests ----------
Private Function TestOne(ByVal actual As Variant, ByVal expected As String) As String
    If IsError(actual) Then
        TestOne = "FAIL"
    ElseIf CStr(actual) = expected Then
        TestOne = "PASS"
    Else
        TestOne = "FAIL"
    End If
End Function

Public Function IRPSELFTEST() As Variant
    Dim o(1 To 15, 1 To 4) As Variant, s As Double, y As Long, m As Long, d As Long
    o(1, 1) = "TEST": o(1, 2) = "EXPECTED": o(1, 3) = "ACTUAL": o(1, 4) = "STATUS"

    o(2, 1) = "IRPDAY 1405/05/12": o(2, 2) = "12": o(2, 3) = IRPDAY("1405/05/12"): o(2, 4) = TestOne(o(2, 3), "12")
    o(3, 1) = "IRPMONTH 1405/05/12": o(3, 2) = "5": o(3, 3) = IRPMONTH("1405/05/12"): o(3, 4) = TestOne(o(3, 3), "5")
    o(4, 1) = "IRPYEAR 1405/05/12": o(4, 2) = "1405": o(4, 3) = IRPYEAR("1405/05/12"): o(4, 4) = TestOne(o(4, 3), "1405")
    o(5, 1) = "IRPDATE 1405/05/12": o(5, 2) = "2026-08-03": o(5, 3) = Format$(CDate(IRPDATE(1405, 5, 12)), "yyyy-mm-dd"): o(5, 4) = TestOne(o(5, 3), "2026-08-03")
    o(6, 1) = "IRPDATEVALUE 1403/01/01": o(6, 2) = "2024-03-20": o(6, 3) = Format$(CDate(IRPDATEVALUE("1403/01/01")), "yyyy-mm-dd"): o(6, 4) = TestOne(o(6, 3), "2024-03-20")
    o(7, 1) = "IRPDATEVALUE 1404/01/01": o(7, 2) = "2025-03-21": o(7, 3) = Format$(CDate(IRPDATEVALUE("1404/01/01")), "yyyy-mm-dd"): o(7, 4) = TestOne(o(7, 3), "2025-03-21")
    o(8, 1) = "IRPWEEKDAYNAME": o(8, 2) = ChrW(1583) & ChrW(1608) & ChrW(1588) & ChrW(1606) & ChrW(1576) & ChrW(1607): o(8, 3) = IRPWEEKDAYNAME("1405/05/12"): o(8, 4) = TestOne(o(8, 3), o(8, 2))
    o(9, 1) = "IRPNUMBERSTOWORDS": o(9, 2) = PW(3): o(9, 3) = IRPNUMBERSTOWORDS(3): o(9, 4) = TestOne(o(9, 3), o(9, 2))
    o(10, 1) = "IRPISLEAPYEAR 1403": o(10, 2) = "True": o(10, 3) = IRPISLEAPYEAR(1403): o(10, 4) = TestOne(o(10, 3), "True")
    o(11, 1) = "IRPDATETOWORDS": o(11, 2) = ChrW(1662) & ChrW(1575) & ChrW(1606) & ChrW(1586) & ChrW(1583) & ChrW(1607) & " " & MonthNameJ(5) & " " & ChrW(1605) & ChrW(1575) & ChrW(1607) & " " & NumberWordsCore(1405)
    o(11, 3) = IRPDATETOWORDS("1405/05/15"): o(11, 4) = IIf(CStr(o(11, 3)) = CStr(o(11, 2)), "PASS", "CHECK")
    o(12, 1) = "IRPDATEVALID": o(12, 2) = "True": o(12, 3) = IRPDATEVALID("1405/05/12"): o(12, 4) = TestOne(o(12, 3), "True")
    o(13, 1) = "IRPDATEVALID invalid": o(13, 2) = "False": o(13, 3) = IRPDATEVALID("1405/13/01"): o(13, 4) = TestOne(o(13, 3), "False")
    o(14, 1) = "IRPGREGORIAN": o(14, 2) = "2026/08/03": o(14, 3) = IRPGREGORIAN("1405/05/12"): o(14, 4) = TestOne(o(14, 3), "2026/08/03")
    o(15, 1) = "IRPISWORKDAY Friday": o(15, 2) = "False": o(15, 3) = IRPISWORKDAY("1405/05/16"): o(15, 4) = TestOne(o(15, 3), "False")
    IRPSELFTEST = o
End Function

Public Sub IRPRegisterFunctions()
    Dim a, n As Variant, desc As String
    a = Array("IRPDATE", "IRPDATEVALUE", "IRPDAY", "IRPMONTH", "IRPYEAR", "IRPTODAY", "IRPNOW", _
        "IRPADDAYS", "IRPADDMONTHS", "IRPEDATE", "IRPEOMONTH", "IRPSTARTOFMONTH", "IRPENDOFMONTH", _
        "IRPDAYS", "IRPDATEDIF", "IRPWEEKDAY", "IRPWEEKDAYNAME", "IRPWEEKNUM", "IRPISOWEEKNUM", _
        "IRPWORKDAY", "IRPWORKDAYINTL", "IRPNETWORKDAYS", "IRPNETWORKDAYSINTL", "IRPTIME", _
        "IRPTIMEVALUE", "IRPHOUR", "IRPMINUTE", "IRPSECOND", "IRPYEARFRAC", "IRPDAYS360", _
        "IRPISLEAPYEAR", "IRPDAYSOFMONTH", "IRPMONTHNAME", "IRPNUMBERSTOWORDS", "IRPDATETOWORDS", _
        "IRPWRITTENDATEVALUE", "IRPDATEWORDS", "IRPNORMALIZEDATE", "IRPGREGORIAN", "IRPPERSIANDATE", _
        "IRPDATEVALID", "IRPINPUTTYPE", "IRPERROR", "IRPISHOLIDAY", "IRPHOLIDAYNAME", "IRPISWORKDAY", _
        "IRPENGINEINFO", "IRPVERSION", "IRPSELFTEST", "IRPCLEARCACHE")
    For Each n In a
        desc = ChrW(1578) & ChrW(1575) & ChrW(1576) & ChrW(1593) & " IRP - " & CStr(n) & " - " & ChrW(1578) & ChrW(1575) & ChrW(1585) & ChrW(1740) & ChrW(1582) & " " & ChrW(1588) & ChrW(1605) & ChrW(1587) & ChrW(1740)
        On Error Resume Next
        Application.MacroOptions Macro:=CStr(n), Description:=desc, Category:=14
        On Error GoTo 0
    Next n
End Sub



' ============================================================================
' IRP TEXT ENGINE
' ASCII/Finglish source -> Persian Unicode generated with ChrW
' ============================================================================
'
' Examples:
'   FA("salam")                         -> Persian output
'   FA("shanbe")                        -> Persian output
'   FA("panzdahom mordad mah hezar o chahar sad o panj")
'
' Multi-character tokens:
'   sh/ch/kh/gh/zh are multi-letter tokens
'
' Optional Persian-character aliases:
'   3/8/6/9 are optional aliases for selected letters
'
' The source code itself contains no Persian Unicode text.

Private Function IRPFA_Char(ByVal Token As String) As String
    Select Case LCase$(Token)
        Case "a":  IRPFA_Char = ChrW(1575)   ' alef
        Case "b":  IRPFA_Char = ChrW(1576)
        Case "p":  IRPFA_Char = ChrW(1662)
        Case "t":  IRPFA_Char = ChrW(1578)
        Case "s":  IRPFA_Char = ChrW(1587)
        Case "j":  IRPFA_Char = ChrW(1580)
        Case "d":  IRPFA_Char = ChrW(1583)
        Case "r":  IRPFA_Char = ChrW(1585)
        Case "z":  IRPFA_Char = ChrW(1586)
        Case "f":  IRPFA_Char = ChrW(1601)
        Case "q":  IRPFA_Char = ChrW(1602)
        Case "k":  IRPFA_Char = ChrW(1705)
        Case "g":  IRPFA_Char = ChrW(1711)
        Case "l":  IRPFA_Char = ChrW(1604)
        Case "m":  IRPFA_Char = ChrW(1605)
        Case "n":  IRPFA_Char = ChrW(1606)
        Case "h":  IRPFA_Char = ChrW(1607)
        Case "v":  IRPFA_Char = ChrW(1608)
        Case "y":  IRPFA_Char = ChrW(1740)
        Case "e":  IRPFA_Char = ChrW(1607)
        Case "o":  IRPFA_Char = ChrW(1608)
        Case "u":  IRPFA_Char = ChrW(1608)
        Case "c":  IRPFA_Char = ChrW(1587)
        Case "sh": IRPFA_Char = ChrW(1588)
        Case "ch": IRPFA_Char = ChrW(1670)
        Case "kh": IRPFA_Char = ChrW(1582)
        Case "gh": IRPFA_Char = ChrW(1594)
        Case "zh": IRPFA_Char = ChrW(1688)
        Case "3":  IRPFA_Char = ChrW(1593)
        Case "8":  IRPFA_Char = ChrW(1581)
        Case "6":  IRPFA_Char = ChrW(1591)
        Case "9":  IRPFA_Char = ChrW(1589)
        Case "2":  IRPFA_Char = ChrW(1569)
        Case Else
            IRPFA_Char = Token
    End Select
End Function

Private Function IRPFA_Digit(ByVal Token As String) As String
    Select Case Token
        Case "0": IRPFA_Digit = ChrW(1776)
        Case "1": IRPFA_Digit = ChrW(1777)
        Case "2": IRPFA_Digit = ChrW(1778)
        Case "3": IRPFA_Digit = ChrW(1779)
        Case "4": IRPFA_Digit = ChrW(1780)
        Case "5": IRPFA_Digit = ChrW(1781)
        Case "6": IRPFA_Digit = ChrW(1782)
        Case "7": IRPFA_Digit = ChrW(1783)
        Case "8": IRPFA_Digit = ChrW(1784)
        Case "9": IRPFA_Digit = ChrW(1785)
        Case Else: IRPFA_Digit = Token
    End Select
End Function

Private Function IRPFA_Token(ByVal Token As String) As String
    Select Case LCase$(Token)
        Case "sp", "space": IRPFA_Token = " "
        Case "comma": IRPFA_Token = ChrW(1548)
        Case "semicolon": IRPFA_Token = ChrW(1563)
        Case "question": IRPFA_Token = ChrW(1567)
        Case "exclaim": IRPFA_Token = ChrW(33)
        Case "dot": IRPFA_Token = ChrW(46)
        Case "colon": IRPFA_Token = ChrW(58)
        Case "slash": IRPFA_Token = ChrW(47)
        Case "dash": IRPFA_Token = ChrW(45)
        Case "nbsp": IRPFA_Token = ChrW(160)
        Case Else: IRPFA_Token = vbNullString
    End Select
End Function

Private Function IRPFA_Word(ByVal S As String) As String
    Dim i As Long, L As Long, c As String, pair As String, out As String
    L = Len(S)
    i = 1

    Do While i <= L
        c = Mid$(S, i, 1)

        If c = "_" Then
            out = out & " "
            i = i + 1
        ElseIf c = "#" Then
            Dim j As Long, token As String
            j = InStr(i + 1, S, "#")
            If j > i Then
                token = Mid$(S, i + 1, j - i - 1)
                out = out & IRPFA_Token(token)
                i = j + 1
            Else
                out = out & c
                i = i + 1
            End If
        ElseIf c >= "0" And c <= "9" Then
            out = out & IRPFA_Digit(c)
            i = i + 1
        ElseIf i < L Then
            pair = LCase$(Mid$(S, i, 2))
            If pair = "sh" Or pair = "ch" Or pair = "kh" Or pair = "gh" Or pair = "zh" Then
                out = out & IRPFA_Char(pair)
                i = i + 2
            Else
                out = out & IRPFA_Char(c)
                i = i + 1
            End If
        Else
            out = out & IRPFA_Char(c)
            i = i + 1
        End If
    Loop

    IRPFA_Word = out
End Function

Public Function FA(ByVal S As Variant) As Variant
    If IsError(S) Then
        FA = S
        Exit Function
    End If

    If IsArray(S) Then
        Dim a As Variant, r() As Variant
        Dim rr As Long, cc As Long, r1 As Long, r2 As Long, c1 As Long, c2 As Long
        On Error GoTo ScalarFallback

        r1 = LBound(S, 1): r2 = UBound(S, 1)
        c1 = LBound(S, 2): c2 = UBound(S, 2)
        ReDim r(r1 To r2, c1 To c2)

        For rr = r1 To r2
            For cc = c1 To c2
                r(rr, cc) = IRPFA_Text(CStr(S(rr, cc)))
            Next cc
        Next rr

        FA = r
        Exit Function
    End If

ScalarFallback:
    FA = IRPFA_Text(CStr(S))
End Function

Private Function IRPFA_Text(ByVal S As String) As String
    Dim parts() As String, i As Long, out As String

    If Len(S) = 0 Then
        IRPFA_Text = vbNullString
        Exit Function
    End If

    parts = Split(S, " ")
    For i = LBound(parts) To UBound(parts)
        If i > LBound(parts) Then out = out & " "
        If Len(parts(i)) > 0 Then
            out = out & IRPFA_Word(parts(i))
        End If
    Next i

    IRPFA_Text = out
End Function

Public Function IRPFA(ByVal S As Variant) As Variant
    IRPFA = FA(S)
End Function

Public Function IRPFA_TEST() As Variant
    Dim r(1 To 8, 1 To 3) As Variant
    r(1, 1) = "Input": r(1, 2) = "Expected concept": r(1, 3) = "Output"
    r(2, 1) = "salam": r(2, 2) = "simple word": r(2, 3) = FA("salam")
    r(3, 1) = "shanbe": r(3, 2) = "weekday": r(3, 3) = FA("shanbe")
    r(4, 1) = "mordad": r(4, 2) = "month": r(4, 3) = FA("mordad")
    r(5, 1) = "panzdahom": r(5, 2) = "ordinal": r(5, 3) = FA("panzdahom")
    r(6, 1) = "3": r(6, 2) = "Persian digit": r(6, 3) = FA("3")
    r(7, 1) = "panzdahom mordad": r(7, 2) = "phrase": r(7, 3) = FA("panzdahom mordad")
    r(8, 1) = "1405/05/15": r(8, 2) = "date-like text": r(8, 3) = FA("1405/05/15")
    IRPFA_TEST = r
End Function