Attribute VB_Name = "mdIrpFunctions"
Option Explicit

Public Function IsZero( _
    ByVal value As Variant, _
    Optional ByVal Char As Variant) As Variant

    Dim HasChar As Boolean

    HasChar = Not IsMissing(Char)

    If IsError(value) Then
        If HasChar Then
            IsZero = vbNullString
        Else
            IsZero = False
        End If
        Exit Function
    End If

    If HasChar Then
        If IsNumeric(value) Then
            If CDbl(value) = 0 Then
                IsZero = Char
            Else
                IsZero = value
            End If
        Else
            IsZero = value
        End If
    Else
        If IsNumeric(value) Then
            IsZero = (CDbl(value) = 0)
        Else
            IsZero = False
        End If
    End If
End Function


Public Function IsTruckType( _
    ByVal truckCode As Variant, _
    Optional ByVal TruckType As Variant) As Variant

    On Error GoTo ErrorHandler

    Dim loTrucks As ListObject
    Dim loHours As ListObject
    Dim codeCol As ListColumn
    Dim TypeCol As ListColumn
    Dim hourDeviceCol As ListColumn
    Dim hourTypeCol As ListColumn

    Dim codeData As Variant
    Dim typeData As Variant
    Dim hourDeviceData As Variant
    Dim hourTypeData As Variant

    Dim inputCodes As Variant
    Dim inputTypes As Variant
    Dim result() As Variant

    Dim codeRows As Long, codeCols As Long
    Dim typeRows As Long, typeCols As Long
    Dim outRows As Long, outCols As Long
    Dim i As Long, j As Long

    Dim hasType As Boolean
    Dim currentHasType As Boolean
    Dim currentCode As Variant
    Dim expectedType As Variant

    hasType = Not IsMissing(TruckType)

    If Not IRPVariantTo2D(truckCode, inputCodes, codeRows, codeCols) Then
        IsTruckType = CVErr(xlErrValue)
        Exit Function
    End If

    If hasType Then
        If Not IRPVariantTo2D(TruckType, inputTypes, typeRows, typeCols) Then
            IsTruckType = CVErr(xlErrValue)
            Exit Function
        End If
    Else
        typeRows = 1
        typeCols = 1
        ReDim inputTypes(1 To 1, 1 To 1)
        inputTypes(1, 1) = Empty
    End If

    If codeRows = 1 And codeCols = 1 Then
        outRows = typeRows
        outCols = typeCols
    Else
        outRows = codeRows
        outCols = codeCols
    End If

    If hasType Then
        If Not (typeRows = 1 And typeCols = 1) Then
            If typeRows <> outRows Or typeCols <> outCols Then
                IsTruckType = CVErr(xlErrValue)
                Exit Function
            End If
        End If

        If Not (codeRows = 1 And codeCols = 1) Then
            If codeRows <> outRows Or codeCols <> outCols Then
                IsTruckType = CVErr(xlErrValue)
                Exit Function
            End If
        End If
    End If

    Set loTrucks = FindIRPTable("tblTrucks")
    If loTrucks Is Nothing Then
        IsTruckType = CVErr(xlErrRef)
        Exit Function
    End If

    Set codeCol = FindIRPColumn(loTrucks, _
        ChrW(&H6A9) & ChrW(&H62F) & " " & _
        ChrW(&H64A) & ChrW(&H6A9) & ChrW(&H62A) & ChrW(&H627))
    Set TypeCol = FindIRPColumn(loTrucks, _
        ChrW(&H646) & ChrW(&H648) & ChrW(&H639))

    If codeCol Is Nothing Or TypeCol Is Nothing Then
        IsTruckType = CVErr(xlErrRef)
        Exit Function
    End If

    If loTrucks.DataBodyRange Is Nothing Then
        IsTruckType = CVErr(xlErrNA)
        Exit Function
    End If

    If Not IRPVariantTo2D(codeCol.DataBodyRange.Value2, codeData, i, j) Then
        IsTruckType = CVErr(xlErrValue)
        Exit Function
    End If
    If Not IRPVariantTo2D(TypeCol.DataBodyRange.Value2, typeData, i, j) Then
        IsTruckType = CVErr(xlErrValue)
        Exit Function
    End If

    Set loHours = FindIRPTable("tblHours")
    If Not loHours Is Nothing Then
        Set hourDeviceCol = FindIRPColumn(loHours, _
            ChrW(&H646) & ChrW(&H627) & ChrW(&H645) & " " & _
            ChrW(&H62F) & ChrW(&H633) & ChrW(&H62A) & _
            ChrW(&H6AF) & ChrW(&H627) & ChrW(&H647))
        Set hourTypeCol = FindIRPColumn(loHours, _
            ChrW(&H646) & ChrW(&H648) & ChrW(&H639) & " " & _
            ChrW(&H6A9) & ChrW(&H627) & ChrW(&H631) & _
            ChrW(&H6A9) & ChrW(&H631) & ChrW(&H62F))

        If Not hourDeviceCol Is Nothing And Not hourTypeCol Is Nothing Then
            If Not loHours.DataBodyRange Is Nothing Then
                If Not IRPVariantTo2D(hourDeviceCol.DataBodyRange.Value2, _
                                      hourDeviceData, i, j) Then
                    IsTruckType = CVErr(xlErrValue)
                    Exit Function
                End If
                If Not IRPVariantTo2D(hourTypeCol.DataBodyRange.Value2, _
                                      hourTypeData, i, j) Then
                    IsTruckType = CVErr(xlErrValue)
                    Exit Function
                End If
            End If
        End If
    End If

    ReDim result(1 To outRows, 1 To outCols)

    For i = 1 To outRows
        For j = 1 To outCols
            If codeRows = 1 And codeCols = 1 Then
                currentCode = inputCodes(1, 1)
            Else
                currentCode = inputCodes(i, j)
            End If

            If hasType Then
                If typeRows = 1 And typeCols = 1 Then
                    expectedType = inputTypes(1, 1)
                Else
                    expectedType = inputTypes(i, j)
                End If
            Else
                expectedType = Empty
            End If

            currentHasType = hasType
            If currentHasType Then
                If Not IsError(expectedType) Then
                    If IsEmpty(expectedType) Or IsNull(expectedType) Then
                        currentHasType = False
                    ElseIf VarType(expectedType) = vbString Then
                        If expectedType = vbNullString Then currentHasType = False
                    End If
                End If
            End If

            If IsError(currentCode) Then
                result(i, j) = currentCode
            ElseIf currentHasType And IsError(expectedType) Then
                result(i, j) = expectedType
            ElseIf IsEmpty(currentCode) Or IsNull(currentCode) Then
                result(i, j) = CVErr(xlErrValue)
            ElseIf VarType(currentCode) = vbString And _
                   Trim$(currentCode) = vbNullString Then
                result(i, j) = CVErr(xlErrValue)
            Else
                result(i, j) = IsTruckTypeCore( _
                    currentCode, currentHasType, expectedType, _
                    codeData, typeData, hourDeviceData, hourTypeData)
            End If
        Next j
    Next i

    If Not IsArray(truckCode) And Not IsObject(truckCode) And _
       Not IsArray(TruckType) And Not IsObject(TruckType) Then
        IsTruckType = result(1, 1)
    Else
        IsTruckType = result
    End If
    Exit Function

ErrorHandler:
    IsTruckType = CVErr(xlErrValue)
End Function


Private Function IsTruckTypeCore( _
    ByVal truckCode As Variant, _
    ByVal hasType As Boolean, _
    ByVal expectedType As Variant, _
    ByVal codeData As Variant, _
    ByVal typeData As Variant, _
    ByVal hourDeviceData As Variant, _
    ByVal hourTypeData As Variant) As Variant

    Dim i As Long
    Dim n As Long
    Dim actualType As Variant

    If IsError(truckCode) Then
        IsTruckTypeCore = truckCode
        Exit Function
    End If
    If IsEmpty(truckCode) Then
        IsTruckTypeCore = CVErr(xlErrNA)
        Exit Function
    End If
    If Trim$(CStr(truckCode)) = vbNullString Then
        IsTruckTypeCore = CVErr(xlErrNA)
        Exit Function
    End If

    n = UBound(codeData, 1)
    For i = 1 To n
        If Not IsError(codeData(i, 1)) Then
            If StrComp(Trim$(CStr(codeData(i, 1))), _
                       Trim$(CStr(truckCode)), vbTextCompare) = 0 Then
                actualType = typeData(i, 1)
                If Not hasType Then
                    IsTruckTypeCore = actualType
                    Exit Function
                End If
                If Not IsError(actualType) Then
                    If StrComp(Trim$(CStr(actualType)), _
                               Trim$(CStr(expectedType)), vbTextCompare) = 0 Then
                        IsTruckTypeCore = True
                        Exit Function
                    End If
                End If
                Exit For
            End If
        End If
    Next i

    If hasType Then
        If IsSpecialHourType(truckCode, expectedType, _
                             hourDeviceData, hourTypeData) Then
            IsTruckTypeCore = True
        Else
            IsTruckTypeCore = False
        End If
        Exit Function
    End If

    IsTruckTypeCore = CVErr(xlErrNA)
End Function


Private Function IsSpecialHourType( _
    ByVal truckCode As Variant, _
    ByVal specialType As Variant, _
    ByVal DeviceData As Variant, _
    ByVal WorkTypeData As Variant) As Boolean

    On Error GoTo ExitFunction

    Dim i As Long
    Dim n As Long
    Dim DeviceName As String
    Dim workType As String

    If Not IsArray(DeviceData) Then Exit Function
    If Not IsArray(WorkTypeData) Then Exit Function

    n = UBound(DeviceData, 1)
    For i = 1 To n
        If Not IsError(DeviceData(i, 1)) And _
           Not IsError(WorkTypeData(i, 1)) Then
            DeviceName = Trim$(CStr(DeviceData(i, 1)))
            workType = Trim$(CStr(WorkTypeData(i, 1)))
            If StrComp(DeviceName, Trim$(CStr(truckCode)), vbTextCompare) = 0 Then
                If StrComp(workType, Trim$(CStr(specialType)), vbTextCompare) = 0 Then
                    IsSpecialHourType = True
                    Exit Function
                End If
            End If
        End If
    Next i

ExitFunction:
End Function


Public Function Devices( _
    Optional ByVal TypesText As Variant, _
    Optional ByVal contractor As Variant) As Variant

    On Error GoTo ErrorHandler

    Dim lo As ListObject
    Dim codeCol As ListColumn
    Dim TypeCol As ListColumn
    Dim contractorCol As ListColumn

    Dim codeData As Variant
    Dim typeData As Variant
    Dim contractorData As Variant

    Dim uniqueTypes() As String
    Dim selectedTypes() As String
    Dim result() As Variant
    Dim typeIndexes As Variant
    Dim typeValue As Variant

    Dim typeCount As Long
    Dim selectedCount As Long
    Dim resultCount As Long
    Dim i As Long, j As Long, k As Long
    Dim typeIndex As Long

    Dim currentType As String
    Dim currentContractor As String
    Dim currentCode As Variant
    Dim allTypes As Boolean
    Dim allContractors As Boolean
    Dim Found As Boolean

    Set lo = FindIRPTable("tblTrucks")
    If lo Is Nothing Then
        Devices = CVErr(xlErrRef)
        Exit Function
    End If

    Set codeCol = FindIRPColumn(lo, _
        ChrW(&H6A9) & ChrW(&H62F) & " " & _
        ChrW(&H64A) & ChrW(&H6A9) & ChrW(&H62A) & ChrW(&H627))
    Set TypeCol = FindIRPColumn(lo, _
        ChrW(&H646) & ChrW(&H648) & ChrW(&H639))
    Set contractorCol = FindIRPColumn(lo, _
        ChrW(&H67E) & ChrW(&H64A) & ChrW(&H645) & _
        ChrW(&H627) & ChrW(&H646) & ChrW(&H6A9) & _
        ChrW(&H627) & ChrW(&H631))

    If codeCol Is Nothing Or TypeCol Is Nothing Or contractorCol Is Nothing Then
        Devices = CVErr(xlErrRef)
        Exit Function
    End If
    If lo.DataBodyRange Is Nothing Then
        Devices = vbNullString
        Exit Function
    End If

    If Not IRPVariantTo2D(codeCol.DataBodyRange.Value2, codeData, i, j) Then
        Devices = CVErr(xlErrValue)
        Exit Function
    End If
    If Not IRPVariantTo2D(TypeCol.DataBodyRange.Value2, typeData, i, j) Then
        Devices = CVErr(xlErrValue)
        Exit Function
    End If
    If Not IRPVariantTo2D(contractorCol.DataBodyRange.Value2, contractorData, i, j) Then
        Devices = CVErr(xlErrValue)
        Exit Function
    End If

    If UBound(codeData, 1) <> UBound(typeData, 1) Or _
       UBound(codeData, 1) <> UBound(contractorData, 1) Then
        Devices = CVErr(xlErrValue)
        Exit Function
    End If

    allTypes = False
    If Not IsArray(TypesText) And Not IsObject(TypesText) Then
        If IsMissing(TypesText) Then
            allTypes = True
        ElseIf IsError(TypesText) Or IsEmpty(TypesText) Then
            allTypes = True
        ElseIf IsNull(TypesText) Then
            allTypes = True
        ElseIf VarType(TypesText) = vbString Then
            allTypes = (Trim$(TypesText) = vbNullString)
        End If
    End If

    allContractors = False
    If IsMissing(contractor) Or IsEmpty(contractor) Or IsNull(contractor) Then
        allContractors = True
    ElseIf IsError(contractor) Then
        Devices = contractor
        Exit Function
    ElseIf VarType(contractor) = vbString Then
        allContractors = (Trim$(contractor) = vbNullString)
    End If

    ReDim uniqueTypes(1 To UBound(typeData, 1))
    For i = 1 To UBound(typeData, 1)
        If Not IsError(typeData(i, 1)) And Not IsNull(typeData(i, 1)) Then
            currentType = Trim$(CStr(typeData(i, 1)))
            If currentType <> vbNullString Then
                Found = False
                For j = 1 To typeCount
                    If StrComp(uniqueTypes(j), currentType, vbTextCompare) = 0 Then
                        Found = True
                        Exit For
                    End If
                Next j
                If Not Found Then
                    typeCount = typeCount + 1
                    uniqueTypes(typeCount) = currentType
                End If
            End If
        End If
    Next i

    If allTypes Then
        selectedCount = typeCount
        If selectedCount = 0 Then
            Devices = vbNullString
            Exit Function
        End If
        ReDim selectedTypes(1 To selectedCount)
        For i = 1 To selectedCount
            selectedTypes(i) = uniqueTypes(i)
        Next i
    Else
        If IsObject(TypesText) Then
            Devices = CVErr(xlErrValue)
            Exit Function
        ElseIf IsArray(TypesText) Then
            typeIndexes = TypesText
        Else
            typeIndexes = Array(TypesText)
        End If

        If IsArray(typeIndexes) Then
            For Each typeValue In typeIndexes
                If Not IsError(typeValue) And Not IsNull(typeValue) Then
                    If IsNumeric(typeValue) Then
                        typeIndex = CLng(typeValue)
                        If typeIndex >= 1 And typeIndex <= typeCount Then
                            Found = False
                            For j = 1 To selectedCount
                                If StrComp(selectedTypes(j), uniqueTypes(typeIndex), vbTextCompare) = 0 Then
                                    Found = True
                                    Exit For
                                End If
                            Next j
                            If Not Found Then
                                selectedCount = selectedCount + 1
                                If selectedCount = 1 Then
                                    ReDim selectedTypes(1 To 1)
                                Else
                                    ReDim Preserve selectedTypes(1 To selectedCount)
                                End If
                                selectedTypes(selectedCount) = uniqueTypes(typeIndex)
                            End If
                        End If
                    End If
                End If
            Next typeValue
        End If
    End If

    If selectedCount = 0 Then
        Devices = vbNullString
        Exit Function
    End If

    ' Count distinct matching device codes.
    For i = 1 To UBound(codeData, 1)
        If Not IsError(codeData(i, 1)) And Not IsNull(codeData(i, 1)) And _
           Not IsError(typeData(i, 1)) And Not IsNull(typeData(i, 1)) And _
           Not IsError(contractorData(i, 1)) And Not IsNull(contractorData(i, 1)) Then

            currentCode = codeData(i, 1)
            currentType = Trim$(CStr(typeData(i, 1)))
            currentContractor = Trim$(CStr(contractorData(i, 1)))

            If Not IsEmpty(currentCode) Then
                If Trim$(CStr(currentCode)) <> vbNullString Then
                    Found = False
                    For j = 1 To selectedCount
                        If StrComp(currentType, selectedTypes(j), vbTextCompare) = 0 Then
                            Found = True
                            Exit For
                        End If
                    Next j

                    If Found Then
                        If allContractors Or StrComp(currentContractor, _
                           CStr(contractor), vbTextCompare) = 0 Then
                            Found = False
                            For j = 1 To i - 1
                                If Not IsError(codeData(j, 1)) And _
                                   Not IsNull(codeData(j, 1)) And _
                                   Not IsError(contractorData(j, 1)) And _
                                   Not IsNull(contractorData(j, 1)) Then
                                    If StrComp(CStr(codeData(j, 1)), _
                                               CStr(currentCode), vbTextCompare) = 0 Then
                                        If allContractors Or _
                                           StrComp(CStr(contractorData(j, 1)), _
                                                   CStr(contractor), vbTextCompare) = 0 Then
                                            Found = True
                                            Exit For
                                        End If
                                    End If
                                End If
                            Next j
                            If Not Found Then resultCount = resultCount + 1
                        End If
                    End If
                End If
            End If
        End If
    Next i

    If resultCount = 0 Then
        Devices = vbNullString
        Exit Function
    End If

    ReDim result(1 To resultCount, 1 To 1)
    k = 0

    For i = 1 To UBound(codeData, 1)
        If Not IsError(codeData(i, 1)) And Not IsNull(codeData(i, 1)) And _
           Not IsError(typeData(i, 1)) And Not IsNull(typeData(i, 1)) And _
           Not IsError(contractorData(i, 1)) And Not IsNull(contractorData(i, 1)) Then

            currentCode = codeData(i, 1)
            currentType = Trim$(CStr(typeData(i, 1)))
            currentContractor = Trim$(CStr(contractorData(i, 1)))

            If Not IsEmpty(currentCode) Then
                If Trim$(CStr(currentCode)) <> vbNullString Then
                    Found = False
                    For j = 1 To selectedCount
                        If StrComp(currentType, selectedTypes(j), vbTextCompare) = 0 Then
                            Found = True
                            Exit For
                        End If
                    Next j

                    If Found Then
                        If allContractors Or StrComp(currentContractor, _
                           CStr(contractor), vbTextCompare) = 0 Then
                            Found = False
                            For j = 1 To k
                                If StrComp(CStr(result(j, 1)), _
                                           CStr(currentCode), vbTextCompare) = 0 Then
                                    Found = True
                                    Exit For
                                End If
                            Next j
                            If Not Found Then
                                k = k + 1
                                result(k, 1) = currentCode
                            End If
                        End If
                    End If
                End If
            End If
        End If
    Next i

    If k = 0 Then
        Devices = vbNullString
    Else
        Devices = result
    End If
    Exit Function

ErrorHandler:
    Devices = CVErr(xlErrValue)
End Function


Public Function IsDeviceType( _
    ByVal DeviceCode As Variant, _
    Optional ByVal DeviceType As Variant) As Variant

    On Error GoTo ErrorHandler

    Dim lo As ListObject
    Dim codeCol As ListColumn
    Dim TypeCol As ListColumn
    Dim codeData As Variant
    Dim typeData As Variant
    Dim inputCodes As Variant
    Dim inputTypes As Variant
    Dim result() As Variant

    Dim codeRows As Long, codeCols As Long
    Dim typeRows As Long, typeCols As Long
    Dim outRows As Long, outCols As Long
    Dim i As Long, j As Long, k As Long

    Dim hasType As Boolean
    Dim Found As Boolean
    Dim currentCode As Variant
    Dim expectedType As Variant
    Dim actualType As Variant

    hasType = Not IsMissing(DeviceType)

    If Not IRPVariantTo2D(DeviceCode, inputCodes, codeRows, codeCols) Then
        IsDeviceType = CVErr(xlErrValue)
        Exit Function
    End If

    If hasType Then
        If Not IRPVariantTo2D(DeviceType, inputTypes, typeRows, typeCols) Then
            IsDeviceType = CVErr(xlErrValue)
            Exit Function
        End If
    Else
        typeRows = 1
        typeCols = 1
        ReDim inputTypes(1 To 1, 1 To 1)
        inputTypes(1, 1) = Empty
    End If

    If codeRows = 1 And codeCols = 1 Then
        outRows = typeRows
        outCols = typeCols
    Else
        outRows = codeRows
        outCols = codeCols
    End If

    If hasType Then
        If Not (typeRows = 1 And typeCols = 1) Then
            If typeRows <> outRows Or typeCols <> outCols Then
                IsDeviceType = CVErr(xlErrValue)
                Exit Function
            End If
        End If
        If Not (codeRows = 1 And codeCols = 1) Then
            If codeRows <> outRows Or codeCols <> outCols Then
                IsDeviceType = CVErr(xlErrValue)
                Exit Function
            End If
        End If
    End If

    Set lo = FindIRPTable("tblTrucks")
    If lo Is Nothing Then
        IsDeviceType = CVErr(xlErrRef)
        Exit Function
    End If

    Set codeCol = FindIRPColumn(lo, _
        ChrW(&H6A9) & ChrW(&H62F) & " " & _
        ChrW(&H64A) & ChrW(&H6A9) & ChrW(&H62A) & ChrW(&H627))
    Set TypeCol = FindIRPColumn(lo, _
        ChrW(&H646) & ChrW(&H648) & ChrW(&H639))

    If codeCol Is Nothing Or TypeCol Is Nothing Then
        IsDeviceType = CVErr(xlErrRef)
        Exit Function
    End If

    If lo.DataBodyRange Is Nothing Then
        ReDim codeData(1 To 1, 1 To 1)
        ReDim typeData(1 To 1, 1 To 1)
        codeData(1, 1) = Empty
        typeData(1, 1) = Empty
    Else
        If Not IRPVariantTo2D(codeCol.DataBodyRange.Value2, codeData, i, j) Then
            IsDeviceType = CVErr(xlErrValue)
            Exit Function
        End If
        If Not IRPVariantTo2D(TypeCol.DataBodyRange.Value2, typeData, i, j) Then
            IsDeviceType = CVErr(xlErrValue)
            Exit Function
        End If
    End If

    ReDim result(1 To outRows, 1 To outCols)

    For i = 1 To outRows
        For j = 1 To outCols
            If codeRows = 1 And codeCols = 1 Then
                currentCode = inputCodes(1, 1)
            Else
                currentCode = inputCodes(i, j)
            End If

            If hasType Then
                If typeRows = 1 And typeCols = 1 Then
                    expectedType = inputTypes(1, 1)
                Else
                    expectedType = inputTypes(i, j)
                End If
            Else
                expectedType = Empty
            End If

            If IsError(currentCode) Then
                result(i, j) = currentCode
            ElseIf IsEmpty(currentCode) Then
                result(i, j) = CVErr(xlErrValue)
            ElseIf IsNull(currentCode) Then
                result(i, j) = CVErr(xlErrValue)
            ElseIf VarType(currentCode) = vbString And _
                   Trim$(currentCode) = vbNullString Then
                result(i, j) = CVErr(xlErrValue)
            ElseIf IsNumeric(currentCode) Then
                result(i, j) = CVErr(xlErrValue)
            ElseIf hasType And IsError(expectedType) Then
                result(i, j) = expectedType
            ElseIf hasType And IsNull(expectedType) Then
                result(i, j) = CVErr(xlErrValue)
            Else
                Found = False
                actualType = vbNullString

                For k = 1 To UBound(codeData, 1)
                    If Not IsError(codeData(k, 1)) And Not IsNull(codeData(k, 1)) Then
                        If StrComp(Trim$(CStr(codeData(k, 1))), _
                                   Trim$(CStr(currentCode)), vbTextCompare) = 0 Then
                            actualType = typeData(k, 1)
                            Found = True
                            Exit For
                        End If
                    End If
                Next k

                If Not hasType Then
                    If Found Then
                        result(i, j) = actualType
                    Else
                        result(i, j) = vbNullString
                    End If
                ElseIf Not Found Then
                    result(i, j) = False
                ElseIf IsError(actualType) Then
                    result(i, j) = actualType
                Else
                    result(i, j) = (StrComp(CStr(actualType), _
                                            CStr(expectedType), vbTextCompare) = 0)
                End If
            End If
        Next j
    Next i

    If Not IsArray(DeviceCode) And Not IsObject(DeviceCode) And _
       Not IsArray(DeviceType) And Not IsObject(DeviceType) Then
        IsDeviceType = result(1, 1)
    Else
        IsDeviceType = result
    End If
    Exit Function

ErrorHandler:
    IsDeviceType = CVErr(xlErrValue)
End Function


Private Function IRPVariantTo2D( _
    ByVal SourceValue As Variant, _
    ByRef OutputArray As Variant, _
    ByRef RowCount As Long, _
    ByRef ColCount As Long) As Boolean

    On Error GoTo ErrorHandler

    Dim sourceArray As Variant
    Dim tempArray() As Variant
    Dim r As Long, c As Long
    Dim i As Long, j As Long

    If IsObject(SourceValue) Then
        If TypeName(SourceValue) <> "Range" Then Exit Function
        sourceArray = SourceValue.Value2
    Else
        sourceArray = SourceValue
    End If

    If IsArray(sourceArray) Then
        On Error Resume Next
        r = UBound(sourceArray, 1) - LBound(sourceArray, 1) + 1
        c = UBound(sourceArray, 2) - LBound(sourceArray, 2) + 1

        If Err.Number <> 0 Then
            Err.Clear
            On Error GoTo ErrorHandler
            r = UBound(sourceArray) - LBound(sourceArray) + 1
            c = 1
            ReDim tempArray(1 To r, 1 To 1)
            For i = 1 To r
                tempArray(i, 1) = sourceArray(LBound(sourceArray) + i - 1)
            Next i
            OutputArray = tempArray
        Else
            On Error GoTo ErrorHandler
            ReDim tempArray(1 To r, 1 To c)
            For i = 1 To r
                For j = 1 To c
                    tempArray(i, j) = sourceArray( _
                        LBound(sourceArray, 1) + i - 1, _
                        LBound(sourceArray, 2) + j - 1)
                Next j
            Next i
            OutputArray = tempArray
        End If
    Else
        r = 1
        c = 1
        ReDim tempArray(1 To 1, 1 To 1)
        tempArray(1, 1) = sourceArray
        OutputArray = tempArray
    End If

    RowCount = r
    ColCount = c
    IRPVariantTo2D = True
    Exit Function

ErrorHandler:
    IRPVariantTo2D = False
End Function


Private Function FindIRPTable(ByVal tableName As String) As ListObject
    Dim ws As Worksheet
    Dim lo As ListObject

    For Each ws In ThisWorkbook.Worksheets
        For Each lo In ws.ListObjects
            If StrComp(lo.Name, tableName, vbTextCompare) = 0 Then
                Set FindIRPTable = lo
                Exit Function
            End If
        Next lo
    Next ws
End Function


Private Function FindIRPColumn( _
    ByVal lo As ListObject, _
    ByVal ColumnName As String) As ListColumn

    Dim Col As ListColumn

    For Each Col In lo.ListColumns
        If NormalizeIRPHeader(Col.Name) = NormalizeIRPHeader(ColumnName) Then
            Set FindIRPColumn = Col
            Exit Function
        End If
    Next Col
End Function


Private Function NormalizeIRPHeader(ByVal HeaderText As String) As String
    HeaderText = Replace(HeaderText, ChrW(32), vbNullString)
    HeaderText = Replace(HeaderText, ChrW(160), vbNullString)
    HeaderText = Replace(HeaderText, ChrW(&H64A), ChrW(&H6CC))
    HeaderText = Replace(HeaderText, ChrW(&H643), ChrW(&H6A9))
    HeaderText = Replace(HeaderText, ChrW(&H640), vbNullString)
    NormalizeIRPHeader = HeaderText
End Function