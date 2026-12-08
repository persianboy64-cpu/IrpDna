Attribute VB_Name = "modFormulaFunctions"
Option Explicit

'========================================================
' PUBLIC WORKSHEET FUNCTIONS
' Internal processing remains in specialized engine modules.
'========================================================

Public Function irpGetServices( _
    Optional ByVal pDevice As Variant, _
    Optional ByVal pYear As Variant, _
    Optional ByVal pMonth As Variant, _
    Optional ByVal pDay As Variant, _
    Optional ByVal pContractor As Variant, _
    Optional ByVal pBase As Variant, _
    Optional ByVal pStep As Variant) As Variant

    irpGetServices = DM3_GetMatrix( _
        pDevice, pYear, pMonth, pDay, _
        pContractor, pBase, pStep, 1)
End Function

Public Function irpGetWeight( _
    Optional ByVal pDevice As Variant, _
    Optional ByVal pYear As Variant, _
    Optional ByVal pMonth As Variant, _
    Optional ByVal pDay As Variant, _
    Optional ByVal pContractor As Variant, _
    Optional ByVal pBase As Variant, _
    Optional ByVal pStep As Variant) As Variant

    irpGetWeight = DM3_GetMatrix( _
        pDevice, pYear, pMonth, pDay, _
        pContractor, pBase, pStep, 2)
End Function

Public Function irpGetWeightAmount( _
    Optional ByVal pDevice As Variant, _
    Optional ByVal pYear As Variant, _
    Optional ByVal pMonth As Variant, _
    Optional ByVal pDay As Variant, _
    Optional ByVal pContractor As Variant, _
    Optional ByVal pBase As Variant, _
    Optional ByVal pStep As Variant) As Variant

    irpGetWeightAmount = DM3_GetMatrix( _
        pDevice, pYear, pMonth, pDay, _
        pContractor, pBase, pStep, 3)
End Function

Public Function irpGetHours( _
    ByVal pYear As Variant, _
    ByVal pMonth As Variant, _
    ByVal pDevice As Variant, _
    Optional ByVal pDay As Variant, _
    Optional ByVal pLabel As Variant, _
    Optional ByVal pType As Variant, _
    Optional ByVal pHourType As Variant) As Variant

    irpGetHours = DM3_GetHoursCore( _
        pYear, pMonth, pDevice, pDay, pLabel, pType, pHourType)
End Function


'========================================================
' irpRate - Rate lookup worksheet function
'========================================================
Public Function irpRate( _
    ByVal operationDate As Variant, _
    ByVal identifier As Variant, _
    Optional ByVal DeviceCode As Variant, _
    Optional ByVal rateType As Variant) As Variant

    On Error GoTo EH

    Dim loRates As ListObject, loTrucks As ListObject, loHours As ListObject
    Dim aIDs As Variant, aDevices As Variant, result() As Variant
    Dim ratesDate As Variant, ratesID As Variant, ratesCode As Variant
    Dim ratesType As Variant, ratesAmount As Variant
    Dim truckCode As Variant, truckKind As Variant, truckWork As Variant
    Dim hourDate As Variant, hourName As Variant, hourType As Variant
    Dim idCount As Long, devCount As Long, r As Long, c As Long
    Dim opDate As Double, rt As Long
    Dim idValue As Variant, dvValue As Variant, roleValue As Variant
    Dim rateLabel As String, regularLabel As String
    Dim resultValue As Variant, specificCode As Variant
    Dim deviceKind As String, isRole As Boolean, isValid As Boolean
    Dim rateExists As Boolean, specificRegular As Variant, generalRegular As Variant
    Dim generalCode As Variant, specialType As String
    Dim truckIndex As Long
    Dim typeCheck As Variant, truckRole As Variant

    If IsError(operationDate) Or Not IsDate(operationDate) And Not IsNumeric(operationDate) Then
        irpRate = CVErr(xlErrValue)
        Exit Function
    End If
    opDate = CDbl(operationDate)

    If Not IRPRate_Flatten(identifier, aIDs, idCount) Then
        irpRate = CVErr(xlErrValue)
        Exit Function
    End If

    If IsMissing(DeviceCode) Then
        aDevices = Array(vbNullString)
        devCount = 1
    Else
        If Not IRPRate_Flatten(DeviceCode, aDevices, devCount) Then
            irpRate = CVErr(xlErrValue)
            Exit Function
        End If
    End If

    rt = 0
    If Not IsMissing(rateType) Then
        If Not IsError(rateType) And Not IsNull(rateType) And Not isEmpty(rateType) Then
            If Len(CStr(rateType)) > 0 Then
                If Not IsNumeric(rateType) Then
                    irpRate = CVErr(xlErrValue)
                    Exit Function
                End If
                rt = CLng(rateType)
            End If
        End If
    End If
    If rt <> 0 And rt <> 1 Then
        irpRate = CVErr(xlErrValue)
        Exit Function
    End If

    Set loRates = IRPRate_FindTable("tblRates")
    Set loTrucks = IRPRate_FindTable("tblTrucks")
    Set loHours = IRPRate_FindTable("tblHours")
    If loRates Is Nothing Or loTrucks Is Nothing Or loHours Is Nothing Then
        irpRate = CVErr(xlErrRef)
        Exit Function
    End If

    If Not IRPRate_ReadColumn(loRates, IRPRate_H_Date(), ratesDate) _
       Or Not IRPRate_ReadColumn(loRates, IRPRate_H_Identifier(), ratesID) _
       Or Not IRPRate_ReadColumn(loRates, IRPRate_H_Code(), ratesCode) _
       Or Not IRPRate_ReadColumn(loRates, IRPRate_H_RateType(), ratesType) _
       Or Not IRPRate_ReadColumn(loRates, IRPRate_H_Amount(), ratesAmount) Then
        irpRate = CVErr(xlErrRef)
        Exit Function
    End If

    If Not IRPRate_ReadColumn(loTrucks, IRPRate_H_UniqueCode(), truckCode) _
       Or Not IRPRate_ReadColumn(loTrucks, IRPRate_H_DeviceType(), truckKind) _
       Or Not IRPRate_ReadColumn(loTrucks, IRPRate_H_WorkType(), truckWork) Then
        irpRate = CVErr(xlErrRef)
        Exit Function
    End If

    If Not IRPRate_ReadColumn(loHours, IRPRate_H_Date(), hourDate) _
       Or Not IRPRate_ReadColumn(loHours, IRPRate_H_DeviceName(), hourName) _
       Or Not IRPRate_ReadColumn(loHours, IRPRate_H_WorkType(), hourType) Then
        irpRate = CVErr(xlErrRef)
        Exit Function
    End If

    regularLabel = IRPRate_Regular()
    rateLabel = IIf(rt = 0, regularLabel, IRPRate_Overtime())
    ReDim result(1 To devCount, 1 To idCount)

    For r = 1 To devCount
        dvValue = aDevices(r)
        For c = 1 To idCount
            idValue = aIDs(c)
            resultValue = Empty

            If IsError(idValue) Or IsError(dvValue) Then
                result(r, c) = CVErr(xlErrValue)
                GoTo NextCell
            End If

            If IRPRate_HourEligibility(idValue, dvValue, opDate, _
                                       hourDate, hourName, hourType) = False Then
                result(r, c) = 0
                GoTo NextCell
            End If

            isValid = True
            If IRPRate_CountMatch(truckKind, idValue) > 0 Then
                typeCheck = IsTruckType(dvValue, idValue)
                If IsError(typeCheck) Then
                    isValid = False
                Else
                    isValid = CBool(typeCheck)
                End If
            End If
            If Not isValid Then
                result(r, c) = 0
                GoTo NextCell
            End If

            rateExists = IRPRate_HasIdentifierRates(ratesID, ratesType, idValue)
            If rateExists Then
                If IRPRate_IsBlankOrRole(dvValue) Then
                    specificCode = 0
                Else
                    truckIndex = IRPRate_FindExact(truckCode, dvValue)
                    If truckIndex > 0 Then
                        specificCode = truckCode(truckIndex)
                    Else
                        specificCode = 0
                    End If
                End If

                resultValue = IRPRate_FindRate(ratesDate, ratesID, ratesCode, _
                                               ratesType, ratesAmount, idValue, _
                                               specificCode, rateLabel, opDate)
                generalCode = 0
                If isEmpty(resultValue) Or (VarType(resultValue) = vbString And resultValue = vbNullString) Then
                    resultValue = IRPRate_FindRate(ratesDate, ratesID, ratesCode, _
                                                   ratesType, ratesAmount, idValue, _
                                                   generalCode, rateLabel, opDate)
                End If

                If rt = 1 Then
                    specificRegular = IRPRate_FindRate(ratesDate, ratesID, ratesCode, _
                                                       ratesType, ratesAmount, idValue, _
                                                       specificCode, regularLabel, opDate)
                    generalRegular = IRPRate_FindRate(ratesDate, ratesID, ratesCode, _
                                                      ratesType, ratesAmount, idValue, _
                                                      0, regularLabel, opDate)
                    If IRPRate_IsBlank(specificRegular) And IRPRate_IsBlank(generalRegular) Then
                        resultValue = vbNullString
                    End If
                End If
            Else
                roleValue = IsDeviceType(idValue)
                If Not IsError(roleValue) And Len(CStr(roleValue)) > 0 Then
                    resultValue = IRPRate_FindRate(ratesDate, ratesID, ratesCode, _
                                                   ratesType, ratesAmount, idValue, _
                                                   0, rateLabel, opDate)
                    If IRPRate_IsBlank(resultValue) Then
                        truckRole = IsTruckType(idValue)
                        If Not IsError(truckRole) Then
                            resultValue = IRPRate_FindRate(ratesDate, ratesID, ratesCode, _
                                                           ratesType, ratesAmount, truckRole, _
                                                           0, rateLabel, opDate)
                        End If
                    End If
                Else
                    isRole = IRPRate_IsRole(dvValue)
                    If isRole Then
                        deviceKind = CStr(dvValue)
                        specificCode = 0
                    Else
                        truckIndex = IRPRate_FindExact(truckCode, dvValue)
                        If truckIndex > 0 Then
                            specificCode = truckCode(truckIndex)
                            deviceKind = IRPRate_SafeText(truckWork(truckIndex))
                        Else
                            specificCode = 0
                            deviceKind = vbNullString
                            truckIndex = IRPRate_FindExact(truckKind, dvValue)
                            If truckIndex > 0 Then deviceKind = IRPRate_SafeText(truckWork(truckIndex))
                        End If
                    End If

                    If Len(deviceKind) > 0 Then
                        resultValue = IRPRate_FindRate(ratesDate, ratesID, ratesCode, _
                                                       ratesType, ratesAmount, idValue, _
                                                       specificCode, deviceKind, opDate)
                        If IRPRate_IsBlank(resultValue) Then
                            resultValue = IRPRate_FindRate(ratesDate, ratesID, ratesCode, _
                                                           ratesType, ratesAmount, idValue, _
                                                           0, deviceKind, opDate)
                        End If
                    Else
                        resultValue = vbNullString
                    End If
                End If
            End If

            If IRPRate_IsBlank(resultValue) Then resultValue = 0
            result(r, c) = resultValue
NextCell:
        Next c
    Next r

    If devCount = 1 And idCount = 1 And Not IsArray(identifier) _
       And Not IsObject(identifier) And (IsMissing(DeviceCode) Or _
       (Not IsArray(DeviceCode) And Not IsObject(DeviceCode))) Then
        irpRate = result(1, 1)
    Else
        irpRate = result
    End If
    Exit Function
EH:
    irpRate = CVErr(xlErrValue)
End Function

Private Function IRPRate_FindTable(ByVal tableName As String) As ListObject
    Dim ws As Worksheet, lo As ListObject
    For Each ws In ThisWorkbook.Worksheets
        For Each lo In ws.ListObjects
            If StrComp(lo.name, tableName, vbTextCompare) = 0 Then
                Set IRPRate_FindTable = lo
                Exit Function
            End If
        Next lo
    Next ws
End Function

Private Function IRPRate_ReadColumn(ByVal lo As ListObject, ByVal header As String, ByRef data As Variant) As Boolean
    Dim lc As ListColumn
    On Error GoTo Fail
    Set lc = lo.ListColumns(header)
    If lo.DataBodyRange Is Nothing Then
        data = Empty
    Else
        data = lc.DataBodyRange.Value2
        If Not IsArray(data) Then
            Dim oneCell(1 To 1, 1 To 1) As Variant
            oneCell(1, 1) = data
            data = oneCell
        End If
    End If
    IRPRate_ReadColumn = True
    Exit Function
Fail:
    IRPRate_ReadColumn = False
End Function

Private Function IRPRate_Flatten(ByVal source As Variant, ByRef output As Variant, ByRef count As Long) As Boolean
    Dim v As Variant, r As Long, c As Long, i As Long, j As Long
    On Error GoTo Fail
    If IsObject(source) Then
        If TypeName(source) <> "Range" Then GoTo Fail
        v = source.Value2
    Else
        v = source
    End If
    If IsArray(v) Then
        If IRPRate_ArrayIs2D(v) Then
            count = (UBound(v, 1) - LBound(v, 1) + 1) * (UBound(v, 2) - LBound(v, 2) + 1)
            ReDim output(1 To count)
            i = 0
            For r = LBound(v, 1) To UBound(v, 1)
                For c = LBound(v, 2) To UBound(v, 2)
                    i = i + 1
                    output(i) = v(r, c)
                Next c
            Next r
        Else
            count = UBound(v) - LBound(v) + 1
            ReDim output(1 To count)
            For i = 1 To count
                output(i) = v(LBound(v) + i - 1)
            Next i
        End If
    Else
        count = 1
        ReDim output(1 To 1)
        output(1) = v
    End If
    IRPRate_Flatten = (count > 0)
    Exit Function
Fail:
    IRPRate_Flatten = False
End Function

Private Function IRPRate_ArrayIs2D(ByVal v As Variant) As Boolean
    Dim n As Long
    On Error GoTo OneD
    n = UBound(v, 2)
    IRPRate_ArrayIs2D = True
    Exit Function
OneD:
    IRPRate_ArrayIs2D = False
End Function

Private Function IRPRate_FindRate(ByVal dates As Variant, ByVal ids As Variant, _
    ByVal codes As Variant, ByVal types As Variant, ByVal amounts As Variant, _
    ByVal identifier As Variant, ByVal code As Variant, ByVal rateType As String, _
    ByVal operationDate As Double) As Variant

    Dim i As Long, n As Long, d As Double, bestDate As Double, bestIndex As Long
    Dim codeMatch As Boolean
    If isEmpty(dates) Then Exit Function
    n = UBound(dates, 1)
    bestDate = -1
    bestIndex = 0
    For i = 1 To n
        If IRPRate_Equal(ids(i, 1), identifier) And IRPRate_Equal(types(i, 1), rateType) Then
            If IRPRate_CodeMatch(codes(i, 1), code) Then
                If Not IsError(dates(i, 1)) And IsNumeric(dates(i, 1)) Then
                    d = CDbl(dates(i, 1))
                    If d <= operationDate And d > bestDate Then
                        bestDate = d
                        bestIndex = i
                    End If
                End If
            End If
        End If
    Next i
    If bestIndex > 0 Then IRPRate_FindRate = amounts(bestIndex, 1)
End Function

Private Function IRPRate_HasIdentifierRates(ByVal ids As Variant, ByVal types As Variant, ByVal identifier As Variant) As Boolean
    Dim i As Long
    If isEmpty(ids) Then Exit Function
    For i = 1 To UBound(ids, 1)
        If IRPRate_Equal(ids(i, 1), identifier) Then
            If IRPRate_Equal(types(i, 1), IRPRate_Regular()) Or _
               IRPRate_Equal(types(i, 1), IRPRate_Overtime()) Then
                IRPRate_HasIdentifierRates = True
                Exit Function
            End If
        End If
    Next i
End Function

Private Function IRPRate_HourEligibility(ByVal identifier As Variant, ByVal device As Variant, _
    ByVal operationDate As Double, ByVal dates As Variant, ByVal names As Variant, _
    ByVal workTypes As Variant) As Boolean
    Dim i As Long, idCount As Long, matches As Long
    If IRPRate_SafeText(device) = vbNullString Then
        IRPRate_HourEligibility = True
        Exit Function
    End If
    If isEmpty(workTypes) Then
        IRPRate_HourEligibility = True
        Exit Function
    End If
    For i = 1 To UBound(workTypes, 1)
        If IRPRate_Equal(workTypes(i, 1), identifier) Then idCount = idCount + 1
    Next i
    If idCount = 0 Then
        IRPRate_HourEligibility = True
        Exit Function
    End If
    For i = 1 To UBound(workTypes, 1)
        If IRPRate_Equal(workTypes(i, 1), identifier) Then
            If IsNumeric(dates(i, 1)) Then
                If irpYEAR(CDbl(dates(i, 1))) = irpYEAR(operationDate) And _
                   irpMONTH(CDbl(dates(i, 1))) = irpMONTH(operationDate) Then
                    If InStr(1, IRPRate_SafeText(names(i, 1)), _
                             IRPRate_SafeText(device), vbTextCompare) > 0 Then
                        matches = matches + 1
                    End If
                End If
            End If
        End If
    Next i
    IRPRate_HourEligibility = (matches > 0)
End Function

Private Function IRPRate_CountMatch(ByVal data As Variant, ByVal Value As Variant) As Long
    Dim i As Long
    If isEmpty(data) Then Exit Function
    For i = 1 To UBound(data, 1)
        If IRPRate_Equal(data(i, 1), Value) Then IRPRate_CountMatch = IRPRate_CountMatch + 1
    Next i
End Function

Private Function IRPRate_FindExact(ByVal data As Variant, ByVal Value As Variant) As Long
    Dim i As Long
    If isEmpty(data) Then Exit Function
    For i = 1 To UBound(data, 1)
        If IRPRate_Equal(data(i, 1), Value) Then
            IRPRate_FindExact = i
            Exit Function
        End If
    Next i
End Function

Private Function IRPRate_CodeMatch(ByVal tableCode As Variant, ByVal requestedCode As Variant) As Boolean
    If IsError(tableCode) Or IsError(requestedCode) Then Exit Function
    If IsNumeric(requestedCode) And CDbl(requestedCode) = 0 Then
        IRPRate_CodeMatch = (isEmpty(tableCode) Or tableCode = vbNullString Or (IsNumeric(tableCode) And CDbl(tableCode) = 0))
    Else
        IRPRate_CodeMatch = IRPRate_Equal(tableCode, requestedCode)
    End If
End Function

Private Function IRPRate_Equal(ByVal a As Variant, ByVal b As Variant) As Boolean
    If IsError(a) Or IsError(b) Or IsNull(a) Or IsNull(b) Then Exit Function
    If isEmpty(a) Then a = vbNullString
    If isEmpty(b) Then b = vbNullString
    If IsNumeric(a) And IsNumeric(b) Then
        IRPRate_Equal = (CDbl(a) = CDbl(b))
    Else
        IRPRate_Equal = IRP_TextEquals(a, b, True)
    End If
End Function

Private Function IRPRate_IsBlank(ByVal v As Variant) As Boolean
    If IsError(v) Then Exit Function
    IRPRate_IsBlank = (isEmpty(v) Or IsNull(v) Or CStr(v) = vbNullString)
End Function

Private Function IRPRate_IsRole(ByVal v As Variant) As Boolean
    IRPRate_IsRole = (IRP_TextEquals(v, IRPRate_Loader(), True) Or _
                      IRP_TextEquals(v, IRPRate_Carrier(), True))
End Function

Private Function IRPRate_IsBlankOrRole(ByVal v As Variant) As Boolean
    IRPRate_IsBlankOrRole = (IRPRate_SafeText(v) = vbNullString Or IRPRate_IsRole(v))
End Function

Private Function IRPRate_SafeText(ByVal v As Variant) As String
    If IsError(v) Or IsNull(v) Or isEmpty(v) Then Exit Function
    IRPRate_SafeText = CStr(v)
End Function

Private Function IRPRate_Regular() As String
    IRPRate_Regular = ChrW(1605) & ChrW(1608) & ChrW(1592) & ChrW(1601) & ChrW(1740)
End Function
Private Function IRPRate_Overtime() As String
    IRPRate_Overtime = ChrW(1575) & ChrW(1590) & ChrW(1575) & ChrW(1601) & ChrW(1607) & " " & ChrW(1705) & ChrW(1575) & ChrW(1585) & ChrW(1740)
End Function
Private Function IRPRate_Loader() As String
    IRPRate_Loader = ChrW(1576) & ChrW(1575) & ChrW(1585) & ChrW(1705) & ChrW(1606) & ChrW(1606) & ChrW(1583) & ChrW(1607)
End Function
Private Function IRPRate_Carrier() As String
    IRPRate_Carrier = ChrW(1576) & ChrW(1575) & ChrW(1585) & ChrW(1711) & ChrW(1740) & ChrW(1585) & ChrW(1606) & ChrW(1583) & ChrW(1607)
End Function
Private Function IRPRate_H_Date() As String: IRPRate_H_Date = ChrW(1578) & ChrW(1575) & ChrW(1585) & ChrW(1740) & ChrW(1582): End Function
Private Function IRPRate_H_Identifier() As String: IRPRate_H_Identifier = ChrW(1588) & ChrW(1606) & ChrW(1575) & ChrW(1587) & ChrW(1607): End Function
Private Function IRPRate_H_Code() As String: IRPRate_H_Code = ChrW(1705) & ChrW(1583): End Function
Private Function IRPRate_H_RateType() As String: IRPRate_H_RateType = ChrW(1606) & ChrW(1608) & ChrW(1593) & " " & ChrW(1578) & ChrW(1593) & ChrW(1585) & ChrW(1601) & ChrW(1607): End Function
Private Function IRPRate_H_Amount() As String: IRPRate_H_Amount = ChrW(1605) & ChrW(1576) & ChrW(1604) & ChrW(1594): End Function
Private Function IRPRate_H_UniqueCode() As String: IRPRate_H_UniqueCode = ChrW(1705) & ChrW(1583) & " " & ChrW(1740) & ChrW(1705) & ChrW(1578) & ChrW(1575): End Function
Private Function IRPRate_H_DeviceType() As String: IRPRate_H_DeviceType = ChrW(1606) & ChrW(1608) & ChrW(1593): End Function
Private Function IRPRate_H_WorkType() As String: IRPRate_H_WorkType = ChrW(1606) & ChrW(1608) & ChrW(1593) & " " & ChrW(1705) & ChrW(1575) & ChrW(1585) & ChrW(1705) & ChrW(1585) & ChrW(1583): End Function
Private Function IRPRate_H_DeviceName() As String: IRPRate_H_DeviceName = ChrW(1606) & ChrW(1575) & ChrW(1605) & " " & ChrW(1583) & ChrW(1587) & ChrW(1578) & ChrW(1711) & ChrW(1575) & ChrW(1607): End Function


'========================================================
' Fuel worksheet functions
' Source: tblGasoline
'========================================================
Public Function irpGetFuelConsumption( _
    ByVal pYear As Variant, _
    ByVal pMonth As Variant, _
    ByVal pDevice As Variant) As Variant

    irpGetFuelConsumption = IRPF_GetFuelTotal(pYear, pMonth, pDevice, 5)
End Function

Public Function irpGetFuelPurchase( _
    ByVal pYear As Variant, _
    ByVal pMonth As Variant, _
    ByVal pDevice As Variant) As Variant

    irpGetFuelPurchase = IRPF_GetFuelTotal(pYear, pMonth, pDevice, 4)
End Function

Private Function IRPF_GetFuelTotal( _
    ByVal pYear As Variant, _
    ByVal pMonth As Variant, _
    ByVal pDevice As Variant, _
    ByVal amountColumn As Long) As Variant

    On Error GoTo EH

    Dim ws As Worksheet
    Dim lo As ListObject
    Dim data As Variant
    Dim i As Long
    Dim y As Long, m As Long
    Dim parts As Variant
    Dim d As Date
    Dim rowYear As Long, rowMonth As Long
    Dim wantedYear As Long, wantedMonth As Long
    Dim deviceFilter As String
    Dim total As Double
    Dim useYear As Boolean, useMonth As Boolean, useDevice As Boolean

    Set lo = IRPF_FindTable("tblGasoline")
    If lo Is Nothing Then
        IRPF_GetFuelTotal = CVErr(xlErrRef)
        Exit Function
    End If
    If lo.DataBodyRange Is Nothing Then
        IRPF_GetFuelTotal = 0#
        Exit Function
    End If

    useYear = Not IRPF_IsFuelWildcard(pYear, 1)
    useMonth = Not IRPF_IsFuelWildcard(pMonth, 2)
    useDevice = Not IRPF_IsFuelWildcard(pDevice, 3)

    If useYear Then
        If Not IsNumeric(pYear) Then
            IRPF_GetFuelTotal = CVErr(xlErrValue)
            Exit Function
        End If
        wantedYear = CLng(pYear)
    End If

    If useMonth Then
        wantedMonth = IRPF_FuelMonthNumber(pMonth)
        If wantedMonth < 1 Or wantedMonth > 12 Then
            IRPF_GetFuelTotal = CVErr(xlErrValue)
            Exit Function
        End If
    End If

    If useDevice Then deviceFilter = CStr(pDevice)

    data = lo.DataBodyRange.Value2

    For i = 1 To UBound(data, 1)
        If Not IsError(data(i, 2)) And Not isEmpty(data(i, 2)) Then
            If IsNumeric(data(i, 2)) Then
                d = CDate(CDbl(data(i, 2)))
            ElseIf IsDate(data(i, 2)) Then
                d = CDate(data(i, 2))
            Else
                GoTo NextFuelRow
            End If

            parts = G2J(Year(d), Month(d), Day(d))
            rowYear = CLng(parts(0))
            rowMonth = CLng(parts(1))

            If useYear And rowYear <> wantedYear Then GoTo NextFuelRow
            If useMonth And rowMonth <> wantedMonth Then GoTo NextFuelRow

            If useDevice Then
                If Not IRP_TextEquals(data(i, 3), deviceFilter) Then GoTo NextFuelRow
            End If

            If Not IsError(data(i, amountColumn)) And IsNumeric(data(i, amountColumn)) Then
                total = total + CDbl(data(i, amountColumn))
            End If
        End If
NextFuelRow:
    Next i

    IRPF_GetFuelTotal = total
    Exit Function

EH:
    IRPF_GetFuelTotal = CVErr(xlErrValue)
End Function

Private Function IRPF_FindTable(ByVal tableName As String) As ListObject
    Dim ws As Worksheet
    Dim lo As ListObject
    For Each ws In ThisWorkbook.Worksheets
        For Each lo In ws.ListObjects
            If StrComp(lo.name, tableName, vbTextCompare) = 0 Then
                Set IRPF_FindTable = lo
                Exit Function
            End If
        Next lo
    Next ws
End Function

Private Function IRPF_IsFuelWildcard(ByVal v As Variant, ByVal kind As Long) As Boolean
    Dim s As String
    If IsError(v) Or IsNull(v) Or isEmpty(v) Then
        IRPF_IsFuelWildcard = True
        Exit Function
    End If
    s = Trim$(CStr(v))
    If s = "" Or s = "*" Then
        IRPF_IsFuelWildcard = True
        Exit Function
    End If
    Select Case kind
        Case 1
            IRPF_IsFuelWildcard = (s = ChrW(&H647) & ChrW(&H645) & ChrW(&H647) & " " & ChrW(&H633) & ChrW(&H627) & ChrW(&H644) & ChrW(&H647) & ChrW(&H627))
        Case 2
            IRPF_IsFuelWildcard = (s = ChrW(&H647) & ChrW(&H645) & ChrW(&H647) & " " & ChrW(&H645) & ChrW(&H627) & ChrW(&H647) & ChrW(&H200C) & ChrW(&H647) & ChrW(&H627))
        Case 3
            IRPF_IsFuelWildcard = (s = ChrW(&H647) & ChrW(&H645) & ChrW(&H647) & " " & ChrW(&H645) & ChrW(&H648) & ChrW(&H627) & ChrW(&H631) & ChrW(&H62F))
    End Select
End Function

Private Function IRPF_FuelMonthNumber(ByVal v As Variant) As Long
    Dim s As String
    s = Trim$(CStr(v))
    If IsNumeric(s) Then
        IRPF_FuelMonthNumber = CLng(s)
        Exit Function
    End If
    Select Case s
        Case ChrW(&H641) & ChrW(&H631) & ChrW(&H648) & ChrW(&H631) & ChrW(&H62F) & ChrW(&H6CC) & ChrW(&H646): IRPF_FuelMonthNumber = 1
        Case ChrW(&H627) & ChrW(&H631) & ChrW(&H62F) & ChrW(&H6CC) & ChrW(&H628) & ChrW(&H647) & ChrW(&H634) & ChrW(&H62A): IRPF_FuelMonthNumber = 2
        Case ChrW(&H62E) & ChrW(&H631) & ChrW(&H62F) & ChrW(&H627) & ChrW(&H62F): IRPF_FuelMonthNumber = 3
        Case ChrW(&H62A) & ChrW(&H6CC) & ChrW(&H631): IRPF_FuelMonthNumber = 4
        Case ChrW(&H645) & ChrW(&H631) & ChrW(&H62F) & ChrW(&H627) & ChrW(&H62F): IRPF_FuelMonthNumber = 5
        Case ChrW(&H634) & ChrW(&H647) & ChrW(&H631) & ChrW(&H6CC) & ChrW(&H648) & ChrW(&H631): IRPF_FuelMonthNumber = 6
        Case ChrW(&H645) & ChrW(&H647) & ChrW(&H631): IRPF_FuelMonthNumber = 7
        Case ChrW(&H622) & ChrW(&H628) & ChrW(&H627) & ChrW(&H646): IRPF_FuelMonthNumber = 8
        Case ChrW(&H622) & ChrW(&H630) & ChrW(&H631): IRPF_FuelMonthNumber = 9
        Case ChrW(&H62F) & ChrW(&H6CC): IRPF_FuelMonthNumber = 10
        Case ChrW(&H628) & ChrW(&H647) & ChrW(&H645) & ChrW(&H646): IRPF_FuelMonthNumber = 11
        Case ChrW(&H627) & ChrW(&H633) & ChrW(&H641) & ChrW(&H646) & ChrW(&H62F): IRPF_FuelMonthNumber = 12
    End Select
End Function

'========================================================
' ConvertYekta - Convert device code to unique device code
'========================================================
Public Function ConvertYekta(ByVal DeviceCode As Variant) As Variant
    On Error GoTo EH

    Dim lo As ListObject
    Dim codes As Variant, uniqueCodes As Variant
    Dim i As Long, hit As Variant

    If IsError(DeviceCode) Then
        ConvertYekta = DeviceCode
        Exit Function
    End If

    Set lo = IRPF_FindTable("tblTrucks")
    If lo Is Nothing Or lo.DataBodyRange Is Nothing Then
        ConvertYekta = CVErr(xlErrRef)
        Exit Function
    End If

    codes = lo.ListColumns(IRPF_Header_Code()).DataBodyRange.Value2
    uniqueCodes = lo.ListColumns(IRPF_Header_UniqueCode()).DataBodyRange.Value2

    If lo.ListRows.count = 1 Then
        If IRPF_SameValue(codes, DeviceCode) Then
            ConvertYekta = uniqueCodes
        Else
            ConvertYekta = CVErr(xlErrNA)
        End If
        Exit Function
    End If

    For i = 1 To UBound(codes, 1)
        If IRPF_SameValue(codes(i, 1), DeviceCode) Then
            ConvertYekta = uniqueCodes(i, 1)
            Exit Function
        End If
    Next i

    ConvertYekta = CVErr(xlErrNA)
    Exit Function
EH:
    ConvertYekta = CVErr(xlErrValue)
End Function

'========================================================
' DevicesCode - Return truck codes filtered by type indexes
' TypesText: blank = all distinct types; otherwise comma-separated indexes
' contractor: blank = all contractors
'========================================================
Public Function DevicesCode(ByVal TypesText As Variant, _
                            ByVal contractor As Variant) As Variant
    On Error GoTo EH

    Dim lo As ListObject
    Dim aCodes As Variant, aTypes As Variant, aContractors As Variant
    Dim typeSet As Object
    Dim typeOrder As Collection
    Dim selected As Object
    Dim tokens As Variant
    Dim token As Variant
    Dim typeValue As String, contractorValue As String
    Dim idx As Long, i As Long, n As Long, outRow As Long
    Dim result() As Variant

    If IsError(TypesText) Or IsError(contractor) Then
        DevicesCode = CVErr(xlErrValue)
        Exit Function
    End If

    Set lo = IRPF_FindTable("tblTrucks")
    If lo Is Nothing Or lo.DataBodyRange Is Nothing Then
        DevicesCode = CVErr(xlErrRef)
        Exit Function
    End If

    aCodes = lo.ListColumns(IRPF_Header_Code()).DataBodyRange.Value2
    aTypes = lo.ListColumns(IRPF_Header_DeviceType()).DataBodyRange.Value2
    aContractors = lo.ListColumns(IRPF_Header_Contractor()).DataBodyRange.Value2

    Set typeSet = CreateObject("Scripting.Dictionary")
    typeSet.CompareMode = vbTextCompare
    Set typeOrder = New Collection

    For i = 1 To lo.ListRows.count
        typeValue = IRPF_SafeString(IRPF_ValueAt(aTypes, i))
        If Len(typeValue) > 0 Then
            If Not typeSet.Exists(typeValue) Then
                typeSet.Add typeValue, typeOrder.count + 1
                typeOrder.Add typeValue
            End If
        End If
    Next i

    Set selected = CreateObject("Scripting.Dictionary")
    selected.CompareMode = vbTextCompare

    If Len(IRPF_SafeString(TypesText)) = 0 Then
        For i = 1 To typeOrder.count
            selected(CStr(typeOrder(i))) = True
        Next i
    Else
        tokens = Split(IRPF_SafeString(TypesText), ",")
        For Each token In tokens
            If Len(Trim$(CStr(token))) > 0 And IsNumeric(Trim$(CStr(token))) Then
                idx = CLng(Trim$(CStr(token)))
                If idx >= 1 And idx <= typeOrder.count Then
                    selected(CStr(typeOrder(idx))) = True
                End If
            End If
        Next token
    End If

    contractorValue = IRPF_SafeString(contractor)

    For i = 1 To lo.ListRows.count
        typeValue = IRPF_SafeString(IRPF_ValueAt(aTypes, i))
        If selected.Exists(typeValue) Then
            If Len(contractorValue) = 0 Or _
               IRP_TextEquals(IRPF_SafeString(IRPF_ValueAt(aContractors, i)), _
                               contractorValue, True) Then
                n = n + 1
            End If
        End If
    Next i

    If n = 0 Then
        DevicesCode = CVErr(xlErrCalc)
        Exit Function
    End If

    ReDim result(1 To n, 1 To 1)
    outRow = 0

    For i = 1 To lo.ListRows.count
        typeValue = IRPF_SafeString(IRPF_ValueAt(aTypes, i))
        If selected.Exists(typeValue) Then
            If Len(contractorValue) = 0 Or _
               IRP_TextEquals(IRPF_SafeString(IRPF_ValueAt(aContractors, i)), _
                               contractorValue, True) Then
                outRow = outRow + 1
                result(outRow, 1) = IRPF_ValueAt(aCodes, i)
            End If
        End If
    Next i

    DevicesCode = result
    Exit Function
EH:
    DevicesCode = CVErr(xlErrValue)
End Function

Private Function IRPF_ValueAt(ByVal data As Variant, ByVal rowIndex As Long) As Variant
    If IsArray(data) Then
        IRPF_ValueAt = data(rowIndex, 1)
    Else
        IRPF_ValueAt = data
    End If
End Function

Private Function IRPF_SameValue(ByVal a As Variant, ByVal b As Variant) As Boolean
    If IsError(a) Or IsError(b) Then Exit Function
    IRPF_SameValue = IRP_TextEquals(IRPF_SafeString(a), IRPF_SafeString(b), True)
End Function

Private Function IRPF_SafeString(ByVal v As Variant) As String
    If IsError(v) Or IsNull(v) Or isEmpty(v) Then
        IRPF_SafeString = vbNullString
    Else
        IRPF_SafeString = IRP_NormalizeText(v)
    End If
End Function

Private Function IRPF_Header_Code() As String
    IRPF_Header_Code = ChrW(1705) & ChrW(1583)
End Function

Private Function IRPF_Header_UniqueCode() As String
    IRPF_Header_UniqueCode = ChrW(1705) & ChrW(1583) & " " & ChrW(1740) & ChrW(1705) & ChrW(1578) & ChrW(1575)
End Function

Private Function IRPF_Header_DeviceType() As String
    IRPF_Header_DeviceType = ChrW(1606) & ChrW(1608) & ChrW(1593)
End Function

Private Function IRPF_Header_Contractor() As String
    IRPF_Header_Contractor = ChrW(1662) & ChrW(1740) & ChrW(1605) & ChrW(1575) & ChrW(1606) & ChrW(1705) & ChrW(1575) & ChrW(1585)
End Function
