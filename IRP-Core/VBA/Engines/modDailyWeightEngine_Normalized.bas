Attribute VB_Name = "modDailyWeightEngine"
Option Explicit

'========================================================
' DAILY WEIGHT ENGINE
' Optimized Data Model Cache + Matrix Aggregation
'========================================================

Private Const DM3_TABLE As String = "qFactDailyWeight"
Private Const DM3_FIELD_COUNT As Long = 19

Private DM3_Loaded As Boolean
Private DM3_Count As Long
Private DM3_LastError As String

'------------------------------
' Cache arrays
'------------------------------

Private DM3_DateValue() As Variant

Private DM3_Device() As String
Private DM3_BaseKey() As String
Private DM3_Contractor() As String
Private DM3_DeviceType() As String
Private DM3_RowType() As String
Private DM3_WorkType() As String
Private DM3_Step() As String

Private DM3_IsWeightCarrier() As Boolean

Private DM3_Year() As Long
Private DM3_Month() As Long
Private DM3_Day() As Long

Private DM3_Services() As Double
Private DM3_Weight() As Double
Private DM3_WeightAmount() As Variant

Private DM3_RegularHours() As Double
Private DM3_RegularAmount() As Variant

Private DM3_OvertimeHours() As Double
Private DM3_OvertimeAmount() As Variant

Private DM3_SpecialHours() As Double
Private DM3_SpecialAmount() As Variant

Private DM3_HourAmount() As Variant

'========================================================
' PUBLIC INTERFACE
'========================================================

Public Function DM3_GetMatrix( _
    ByVal pDevice As Variant, _
    ByVal pYear As Variant, _
    ByVal pMonth As Variant, _
    ByVal pDay As Variant, _
    ByVal pContractor As Variant, _
    ByVal pBase As Variant, _
    ByVal pStep As Variant, _
    ByVal Metric As Long) As Variant

    Dim errNumber As Long
    Dim errDescription As String

    On Error GoTo EH

    If Not DM3_EnsureLoaded() Then
        DM3_GetMatrix = CVErr(xlErrValue)
        Exit Function
    End If

    DM3_GetMatrix = DM3_BuildMatrix( _
        pDevice, pYear, pMonth, pDay, _
        pContractor, pBase, pStep, Metric)

    Exit Function

EH:

    errNumber = Err.Number
    errDescription = Err.Description
    DM3_LastError = "DM3_GetMatrix: " & errNumber & " - " & errDescription

    DMError_SetContext "GetMatrix", DM3_TABLE, "Metric", CStr(Metric)
    DMError_PushTrace "DM3_GetMatrix"
    Call DMError_LogDetailed( _
        "modDailyWeightEngine", "DM3_GetMatrix", "IRP-E-005", _
        errNumber, errDescription, "BuildResult", DM3_TABLE, _
        "Metric", CStr(Metric))

    DM3_GetMatrix = CVErr(xlErrValue)

End Function

Public Function DM3_IsLoaded() As Boolean
    DM3_IsLoaded = DM3_Loaded
End Function

Public Function DM3_RecordCount() As Long
    DM3_RecordCount = DM3_Count
End Function

Public Function DM3_LastErrorText() As String
    DM3_LastErrorText = DM3_LastError
End Function

'========================================================
' LOAD CONTROL
'========================================================

Private Function DM3_EnsureLoaded() As Boolean

    If DM3_Loaded Then
        DM3_EnsureLoaded = True
    Else
        DM3_EnsureLoaded = DM3_LoadData()
    End If

End Function

'========================================================
' DAX SOURCE FIELD NAMES
'========================================================

Private Function DM3_SourceField(ByVal FieldIndex As Long) As String

    Select Case FieldIndex

        Case 1
            DM3_SourceField = _
                ChrW(1578) & ChrW(1575) & ChrW(1585) & _
                ChrW(1740) & ChrW(1582)

        Case 2
            DM3_SourceField = _
                ChrW(1705) & ChrW(1583) & ChrW(32) & _
                ChrW(1583) & ChrW(1587) & ChrW(1578) & _
                ChrW(1711) & ChrW(1575) & ChrW(1607)

        Case 3
            DM3_SourceField = _
                ChrW(1705) & ChrW(1604) & ChrW(1740) & _
                ChrW(1583) & ChrW(32) & ChrW(1605) & _
                ChrW(1576) & ChrW(1606) & ChrW(1575)

        Case 4
            DM3_SourceField = _
                ChrW(1662) & ChrW(1604) & ChrW(1607)

        Case 5
            DM3_SourceField = _
                ChrW(1606) & ChrW(1608) & ChrW(1593) & _
                ChrW(32) & ChrW(1585) & ChrW(1583) & _
                ChrW(1740) & ChrW(1601)

        Case 6
            DM3_SourceField = _
                ChrW(1606) & ChrW(1608) & ChrW(1593) & _
                ChrW(32) & ChrW(1705) & ChrW(1575) & _
                ChrW(1585) & ChrW(1705) & ChrW(1585) & _
                ChrW(1583)

        Case 7
            DM3_SourceField = _
                ChrW(1578) & ChrW(1593) & ChrW(1583) & _
                ChrW(1575) & ChrW(1583) & ChrW(32) & _
                ChrW(1587) & ChrW(1585) & ChrW(1608) & _
                ChrW(1740) & ChrW(1587)

        Case 8
            DM3_SourceField = _
                ChrW(1580) & ChrW(1605) & ChrW(1593) & _
                ChrW(32) & ChrW(1608) & ChrW(1586) & _
                ChrW(1606)

        Case 9
            DM3_SourceField = _
                ChrW(1705) & ChrW(1575) & ChrW(1585) & _
                ChrW(1705) & ChrW(1585) & ChrW(1583) & _
                ChrW(32) & ChrW(1585) & ChrW(1740) & _
                ChrW(1575) & ChrW(1604) & ChrW(1740) & _
                ChrW(32) & ChrW(1608) & ChrW(1586) & _
                ChrW(1606)

        Case 10
            DM3_SourceField = _
                ChrW(1587) & ChrW(1575) & ChrW(1593) & _
                ChrW(1578) & ChrW(32) & ChrW(1605) & _
                ChrW(1608) & ChrW(1592) & ChrW(1601) & _
                ChrW(1740)

        Case 11
            DM3_SourceField = _
                ChrW(1605) & ChrW(1576) & ChrW(1604) & _
                ChrW(1594) & ChrW(32) & ChrW(1605) & _
                ChrW(1608) & ChrW(1592) & ChrW(1601) & _
                ChrW(1740)

        Case 12
            DM3_SourceField = _
                ChrW(1587) & ChrW(1575) & ChrW(1593) & _
                ChrW(1578) & ChrW(32) & ChrW(1575) & _
                ChrW(1590) & ChrW(1575) & ChrW(1601) & _
                ChrW(1607) & ChrW(32) & ChrW(1705) & _
                ChrW(1575) & ChrW(1585) & ChrW(1740)

        Case 13
            DM3_SourceField = _
                ChrW(1605) & ChrW(1576) & ChrW(1604) & _
                ChrW(1594) & ChrW(32) & ChrW(1575) & _
                ChrW(1590) & ChrW(1575) & ChrW(1601) & _
                ChrW(1607) & ChrW(32) & ChrW(1705) & _
                ChrW(1575) & ChrW(1585) & ChrW(1740)

        Case 14
            DM3_SourceField = _
                ChrW(1587) & ChrW(1575) & ChrW(1593) & _
                ChrW(1578) & ChrW(32) & ChrW(1705) & _
                ChrW(1575) & ChrW(1585) & ChrW(1705) & _
                ChrW(1585) & ChrW(1583) & ChrW(32) & _
                ChrW(1582) & ChrW(1575) & ChrW(1589)

        Case 15
            DM3_SourceField = _
                ChrW(1605) & ChrW(1576) & ChrW(1604) & _
                ChrW(1594) & ChrW(32) & ChrW(1705) & _
                ChrW(1575) & ChrW(1585) & ChrW(1705) & _
                ChrW(1585) & ChrW(1583) & ChrW(32) & _
                ChrW(1582) & ChrW(1575) & ChrW(1589)

        Case 16
            DM3_SourceField = _
                ChrW(1580) & ChrW(1605) & ChrW(1593) & _
                ChrW(32) & ChrW(1705) & ChrW(1575) & _
                ChrW(1585) & ChrW(1705) & ChrW(1585) & _
                ChrW(1583) & ChrW(32) & ChrW(1585) & _
                ChrW(1740) & ChrW(1575) & ChrW(1604) & _
                ChrW(1740) & ChrW(32) & ChrW(1587) & _
                ChrW(1575) & ChrW(1593) & ChrW(1578)

        Case 17
            DM3_SourceField = _
                ChrW(1662) & ChrW(1740) & ChrW(1605) & _
                ChrW(1575) & ChrW(1606) & ChrW(1705) & _
                ChrW(1575) & ChrW(1585)

        Case 18
            DM3_SourceField = _
                ChrW(1606) & ChrW(1608) & ChrW(1593) & _
                ChrW(32) & ChrW(1583) & ChrW(1587) & _
                ChrW(1578) & ChrW(1711) & ChrW(1575) & _
                ChrW(1607)

        Case 19
            DM3_SourceField = "IsWeightCarrier"

        Case Else
            Err.Raise 5, "DM3_SourceField", "Invalid field index"

    End Select

End Function


'========================================================
' LOAD DATA MODEL
'========================================================

Public Function DM3_LoadData(Optional ByVal ForceReload As Boolean = False) As Boolean

    Dim raw As Variant
    Dim ColumnNames As Variant
    Dim columnIndex(1 To DM3_FIELD_COUNT) As Long

    Dim n As Long
    Dim i As Long
    Dim errNumber As Long
    Dim errDescription As String
    Dim technicalCode As String
    Dim failedStage As String

    On Error GoTo EH

    DM3_ClearCache

    '--------------------------------------------
    ' Load table through the general cache layer
    '--------------------------------------------

    If Not DMCache_EnsureLoaded(DM3_TABLE, ForceReload) Then

        DM3_LastError = DMCache_LastErrorText()

        If Len(DM3_LastError) = 0 Then
            DM3_LastError = "Unable to load Data Model table."
        End If

        DMError_SetContext "EnsureCacheLoaded", DM3_TABLE, "ForceReload", CStr(ForceReload)
        DMError_PushTrace "DM3_LoadData <- DMCache_EnsureLoaded"
        Call DMError_LogDetailed( _
            "modDailyWeightEngine", "DM3_LoadData", "IRP-E-001", _
            vbObjectError + 3100, DM3_LastError, "EnsureCacheLoaded", _
            DM3_TABLE, "ForceReload", CStr(ForceReload))

        GoTo Failed

    End If

    raw = DMCache_GetData(DM3_TABLE)
    ColumnNames = DMCache_GetColumnNames(DM3_TABLE)

    n = DMCache_GetRowCount(DM3_TABLE)

    If n < 0 Then
        Err.Raise vbObjectError + 3101, _
                  "DM3_LoadData", _
                  "Invalid row count."
    End If

    '--------------------------------------------
    ' Resolve required columns by their names
    '--------------------------------------------

    For i = 1 To DM3_FIELD_COUNT

        columnIndex(i) = DM3_FindColumnIndex( _
            ColumnNames, DM3_SourceField(i))

        If columnIndex(i) = 0 Then

            Err.Raise vbObjectError + 3102, _
                      "DM3_LoadData", _
                      "Required column not found: " & _
                      DM3_SourceField(i)

        End If

    Next i

    '--------------------------------------------
    ' Validate returned data dimensions
    '--------------------------------------------

    If n > 0 Then

        If Not IsArray(raw) Then

            Err.Raise vbObjectError + 3103, _
                      "DM3_LoadData", _
                      "Cache data is not an array."

        End If

        If UBound(raw, 1) - LBound(raw, 1) + 1 <> n Then

            Err.Raise vbObjectError + 3104, _
                      "DM3_LoadData", _
                      "Cache row count does not match data."

        End If

    End If

    DM3_Count = n

    If n = 0 Then

        DM3_Loaded = True
        DM3_LastError = vbNullString
        DM3_LoadData = True

        Exit Function

    End If

    '--------------------------------------------
    ' Allocate engine arrays
    '--------------------------------------------

    ReDim DM3_DateValue(1 To n)

    ReDim DM3_Device(1 To n)
    ReDim DM3_BaseKey(1 To n)
    ReDim DM3_Contractor(1 To n)
    ReDim DM3_DeviceType(1 To n)
    ReDim DM3_RowType(1 To n)
    ReDim DM3_WorkType(1 To n)
    ReDim DM3_Step(1 To n)

    ReDim DM3_IsWeightCarrier(1 To n)

    ReDim DM3_Year(1 To n)
    ReDim DM3_Month(1 To n)
    ReDim DM3_Day(1 To n)

    ReDim DM3_Services(1 To n)
    ReDim DM3_Weight(1 To n)
    ReDim DM3_WeightAmount(1 To n)

    ReDim DM3_RegularHours(1 To n)
    ReDim DM3_RegularAmount(1 To n)

    ReDim DM3_OvertimeHours(1 To n)
    ReDim DM3_OvertimeAmount(1 To n)

    ReDim DM3_SpecialHours(1 To n)
    ReDim DM3_SpecialAmount(1 To n)

    ReDim DM3_HourAmount(1 To n)

    '--------------------------------------------
    ' Transfer cache data into engine arrays
    '--------------------------------------------

    For i = 1 To n

        DM3_DateValue(i) = _
            raw(i, columnIndex(1))

        DM3_Device(i) = _
            DM3_Text(raw(i, columnIndex(2)))

        DM3_BaseKey(i) = _
            DM3_NormalizeBase(raw(i, columnIndex(3)))

        DM3_Step(i) = _
            DM3_Text(raw(i, columnIndex(4)))

        DM3_RowType(i) = _
            DM3_Text(raw(i, columnIndex(5)))

        DM3_WorkType(i) = _
            DM3_Text(raw(i, columnIndex(6)))

        DM3_Services(i) = _
            DM3_Number(raw(i, columnIndex(7)))

        DM3_Weight(i) = _
            DM3_Number(raw(i, columnIndex(8)))

        DM3_WeightAmount(i) = _
            raw(i, columnIndex(9))

        DM3_RegularHours(i) = _
            DM3_Number(raw(i, columnIndex(10)))

        DM3_RegularAmount(i) = _
            raw(i, columnIndex(11))

        DM3_OvertimeHours(i) = _
            DM3_Number(raw(i, columnIndex(12)))

        DM3_OvertimeAmount(i) = _
            raw(i, columnIndex(13))

        DM3_SpecialHours(i) = _
            DM3_Number(raw(i, columnIndex(14)))

        DM3_SpecialAmount(i) = _
            raw(i, columnIndex(15))

        DM3_HourAmount(i) = _
            raw(i, columnIndex(16))

        DM3_Contractor(i) = _
            DM3_Text(raw(i, columnIndex(17)))

        DM3_DeviceType(i) = _
            DM3_Text(raw(i, columnIndex(18)))

        DM3_IsWeightCarrier(i) = _
            DM3_Boolean(raw(i, columnIndex(19)))

        DM3_GetDateParts _
            DM3_DateValue(i), _
            DM3_Year(i), _
            DM3_Month(i), _
            DM3_Day(i)

    Next i

    DM3_Loaded = True
    DM3_LastError = vbNullString
    DM3_LoadData = True

    Exit Function

Failed:

    DM3_Loaded = False
    DM3_Count = 0
    DM3_LoadData = False

    Exit Function

EH:

    errNumber = Err.Number
    errDescription = Err.Description
    DM3_LastError = "DM3_LoadData: " & errNumber & " - " & errDescription

    Select Case errNumber
        Case vbObjectError + 3101
            technicalCode = "IRP-E-001"
            failedStage = "ValidateRowCount"
        Case vbObjectError + 3102
            technicalCode = "IRP-E-002"
            failedStage = "ResolveColumns"
        Case vbObjectError + 3103, vbObjectError + 3104
            technicalCode = "IRP-E-004"
            failedStage = "ValidateArrayDimensions"
        Case Else
            technicalCode = "IRP-E-003"
            failedStage = "TransferAndConvertData"
    End Select

    DMError_SetContext failedStage, DM3_TABLE, "DataModelLoad", DM3_LastError
    DMError_PushTrace "DM3_LoadData <- DMCache_GetData / DMCache_GetColumnNames"
    Call DMError_LogDetailed( _
        "modDailyWeightEngine", "DM3_LoadData", technicalCode, _
        errNumber, errDescription, failedStage, DM3_TABLE, _
        "DataModelLoad", DM3_LastError)

    DM3_Loaded = False
    DM3_Count = 0
    DM3_LoadData = False

End Function


Private Function DM3_FindColumnIndex( _
    ByVal ColumnNames As Variant, _
    ByVal RequestedName As String) As Long

    Dim i As Long
    Dim requested As String

    DM3_FindColumnIndex = 0

    If Not IsArray(ColumnNames) Then Exit Function

    requested = DM3_Text(RequestedName)

    For i = LBound(ColumnNames) To UBound(ColumnNames)

        If StrComp( _
            DM3_Text(ColumnNames(i)), _
            requested, _
            vbBinaryCompare) = 0 Then

            DM3_FindColumnIndex = i
            Exit Function

        End If

    Next i

End Function

'========================================================
' DATE PARTS
'========================================================

Private Sub DM3_GetDateParts( _
    ByVal v As Variant, _
    ByRef y As Long, _
    ByRef m As Long, _
    ByRef d As Long)

    On Error GoTo EH

    y = 0
    m = 0
    d = 0

    If IsError(v) Then Exit Sub
    If IsNull(v) Then Exit Sub
    If isEmpty(v) Then Exit Sub

    irpGetJalaliParts v, y, m, d

    Exit Sub

EH:

    y = 0
    m = 0
    d = 0

End Sub

'========================================================
' MATRIX BUILDER
' Corrected Collection / Dictionary handling
'========================================================

Private Function DM3_BuildMatrix( _
    ByVal pDevice As Variant, _
    ByVal pYear As Variant, _
    ByVal pMonth As Variant, _
    ByVal pDay As Variant, _
    ByVal pContractor As Variant, _
    ByVal pBase As Variant, _
    ByVal pStep As Variant, _
    ByVal Metric As Long) As Variant

    Dim deviceValues As Variant
    Dim baseValues As Variant

    Dim deviceMap As Object
    Dim baseMap As Object
    Dim selectedBaseMap As Object

    Dim result() As Variant
    Dim rowIndexes As Collection
    Dim Item As Variant

    Dim deviceRows As Boolean
    Dim baseRows As Boolean
    Dim allDevices As Boolean
    Dim allBases As Boolean
    Dim dailyMode As Boolean
    Dim horizontal As Boolean

    Dim deviceFilter As String
    Dim contractorFilter As String
    Dim stepFilter As String
    Dim baseFilter As String

    Dim yearFilter As Long
    Dim monthFilter As Long
    Dim dayLimit As Long

    Dim nDevices As Long
    Dim nBases As Long
    Dim nRows As Long
    Dim nCols As Long

    Dim deviceKey As String
    Dim baseKey As String

    Dim i As Long
    Dim k As Long
    Dim rowIndex As Long
    Dim colIndex As Long

    Dim valueToAdd As Double
    Dim recordDateValid As Boolean
    Dim errNumber As Long
    Dim errDescription As String

    On Error GoTo EH

    If Metric < 1 Or Metric > 3 Then
        Err.Raise 5, "DM3_BuildMatrix", "Invalid metric."
    End If

    allDevices = DM3_IsAll(pDevice)
    allBases = DM3_IsAll(pBase)

    deviceRows = DM3_IsVectorArgument(pDevice)
    baseRows = DM3_IsVectorArgument(pBase)

    If DM3_IsMultiCellNonVector(pDevice) Or _
       DM3_IsMultiCellNonVector(pBase) Then
        Err.Raise 5, "DM3_BuildMatrix", _
                  "Device and base inputs must be one-dimensional vectors."
    End If

    deviceValues = DM3_Flatten(pDevice)
    baseValues = DM3_Flatten(pBase)

    contractorFilter = DM3_ScalarText(pContractor)
    stepFilter = DM3_ScalarText(pStep)

    yearFilter = DM3_ScalarLong(pYear)
    monthFilter = DM3_ScalarLong(pMonth)
    dayLimit = DM3_GetDayLimit(pDay)

    deviceFilter = vbNullString
    baseFilter = vbNullString

    If Not allDevices And Not deviceRows Then
        deviceFilter = DM3_ScalarText(pDevice)
    End If

    If Not allBases And Not baseRows Then
        baseFilter = DM3_NormalizeBase(pBase)
    End If

    '--------------------------------------------
    ' Count output axes
    '--------------------------------------------

    If deviceRows Then

        nDevices = DM3_ArrayCount(deviceValues)

        If nDevices < 1 Then
            Err.Raise 5, "DM3_BuildMatrix", _
                      "Device array is empty."
        End If

    End If

    If baseRows Then

        nBases = DM3_ArrayCount(baseValues)

        If nBases < 1 Then
            Err.Raise 5, "DM3_BuildMatrix", _
                      "Base array is empty."
        End If

    End If

    '--------------------------------------------
    ' Output mode
    '--------------------------------------------

    dailyMode = _
        Not deviceRows And _
        Not baseRows And _
        Len(deviceFilter) > 0 And _
        dayLimit > 0 And _
        yearFilter > 0 And _
        monthFilter > 0

    If deviceRows Then

        nRows = nDevices
        nCols = 1
        horizontal = DM3_IsHorizontalArgument(pDevice)

    ElseIf baseRows Then

        nRows = 1
        nCols = nBases
        horizontal = DM3_IsHorizontalArgument(pBase)

    ElseIf dailyMode Then

        nRows = dayLimit
        nCols = 1
        horizontal = False

    Else

        nRows = 1
        nCols = 1
        horizontal = False

    End If

    ReDim result(1 To nRows, 1 To nCols)

    '--------------------------------------------
    ' Build device output index
    ' Duplicate input devices retain all positions.
    '--------------------------------------------

    Set deviceMap = CreateObject("Scripting.Dictionary")
    deviceMap.CompareMode = vbBinaryCompare

    If deviceRows Then

        For k = 1 To nDevices

            deviceKey = DM3_Text( _
                deviceValues(LBound(deviceValues) + k - 1))

            If Len(deviceKey) > 0 Then
                DM3_AddIndex deviceMap, deviceKey, k
            End If

        Next k

    End If

    '--------------------------------------------
    ' Build base output index
    '--------------------------------------------

    Set baseMap = CreateObject("Scripting.Dictionary")
    baseMap.CompareMode = vbBinaryCompare

    Set selectedBaseMap = CreateObject("Scripting.Dictionary")
    selectedBaseMap.CompareMode = vbBinaryCompare

    If baseRows Then

        For k = 1 To nBases

            baseKey = DM3_NormalizeBase( _
                baseValues(LBound(baseValues) + k - 1))

            If Len(baseKey) > 0 Then

                selectedBaseMap(baseKey) = True

                If Not deviceRows Then
                    DM3_AddIndex baseMap, baseKey, k
                End If

            End If

        Next k

    ElseIf Not allBases Then

        selectedBaseMap(baseFilter) = True

    End If

    '--------------------------------------------
    ' Scan records
    '--------------------------------------------

    For i = 1 To DM3_Count

        ' Date validity
        recordDateValid = _
            (DM3_Year(i) > 0 And _
             DM3_Month(i) > 0 And _
             DM3_Day(i) > 0)

        If Not recordDateValid Then GoTo NextRecord

        ' Year
        If yearFilter > 0 Then
            If DM3_Year(i) <> yearFilter Then GoTo NextRecord
        End If

        ' Month
        If monthFilter > 0 Then
            If DM3_Month(i) <> monthFilter Then GoTo NextRecord
        End If

        ' Day cutoff
        If dayLimit > 0 Then

            If DM3_Day(i) > dayLimit Then GoTo NextRecord

        End If

        ' Contractor
        If Len(contractorFilter) > 0 Then

            If Not IRP_TextEquals(DM3_Contractor(i), contractorFilter) Then
                GoTo NextRecord
            End If

        End If

        ' Step
        If Len(stepFilter) > 0 Then

            If Not IRP_TextEquals(DM3_Step(i), stepFilter) Then
                GoTo NextRecord
            End If

        End If

        ' Device
        If deviceRows Then

            deviceKey = DM3_Device(i)

            If Not deviceMap.Exists(deviceKey) Then
                GoTo NextRecord
            End If

            Set rowIndexes = deviceMap(deviceKey)

        ElseIf Len(deviceFilter) > 0 Then

            If Not IRP_TextEquals(DM3_Device(i), deviceFilter) Then
                GoTo NextRecord
            End If

        Else

            If Not DM3_IsWeightCarrier(i) Then
                GoTo NextRecord
            End If

        End If

        ' Base
        baseKey = DM3_BaseKey(i)

        If baseRows Then

            If Not selectedBaseMap.Exists(baseKey) Then
                GoTo NextRecord
            End If

        ElseIf Not allBases Then

            If Not IRP_TextEquals(baseKey, baseFilter) Then
                GoTo NextRecord
            End If

        End If

        ' Metric
        Select Case Metric

            Case 1
                valueToAdd = DM3_Services(i)

            Case 2
                valueToAdd = DM3_Weight(i)

            Case 3
                valueToAdd = DM3_Number(DM3_WeightAmount(i))

        End Select

        ' Output position
        If deviceRows Then

            For Each Item In rowIndexes

                rowIndex = CLng(Item)

                result(rowIndex, 1) = _
                    DM3_Number(result(rowIndex, 1)) + valueToAdd

            Next Item

        ElseIf baseRows Then

            If Not baseMap.Exists(baseKey) Then GoTo NextRecord

            Set rowIndexes = baseMap(baseKey)

            For Each Item In rowIndexes

                colIndex = CLng(Item)

                result(1, colIndex) = _
                    DM3_Number(result(1, colIndex)) + valueToAdd

            Next Item

        ElseIf dailyMode Then

            rowIndex = DM3_Day(i)

            If rowIndex >= 1 And rowIndex <= nRows Then

                result(rowIndex, 1) = _
                    DM3_Number(result(rowIndex, 1)) + valueToAdd

            End If

        Else

            result(1, 1) = _
                DM3_Number(result(1, 1)) + valueToAdd

        End If

NextRecord:

    Next i

    '--------------------------------------------
    ' Return orientation
    '--------------------------------------------

    If deviceRows Then

        If horizontal Then
            DM3_BuildMatrix = DM3_TransposeMatrix(result)
        Else
            DM3_BuildMatrix = result
        End If

    ElseIf baseRows Then

        If horizontal Then
            DM3_BuildMatrix = result
        Else
            DM3_BuildMatrix = DM3_TransposeMatrix(result)
        End If

    Else

        DM3_BuildMatrix = result

    End If

        Exit Function

EH:

        errNumber = Err.Number
        errDescription = Err.Description
        DM3_LastError = "DM3_BuildMatrix: " & errNumber & " - " & errDescription

        DMError_SetContext "AggregateMatrix", DM3_TABLE, "Metric", CStr(Metric)
        DMError_PushTrace "DM3_GetMatrix <- DM3_BuildMatrix"
        Call DMError_LogDetailed( _
            "modDailyWeightEngine", "DM3_BuildMatrix", "IRP-E-005", _
            errNumber, errDescription, "AggregateMatrix", DM3_TABLE, _
            "Metric", CStr(Metric))

        DM3_BuildMatrix = CVErr(xlErrValue)

End Function
    



Private Function DM3_IsMultiCellNonVector( _
    ByVal v As Variant) As Boolean

    On Error GoTo EH

    If IsObject(v) Then

        If TypeName(v) = "Range" Then
            DM3_IsMultiCellNonVector = _
                (v.Cells.CountLarge > 1) And _
                Not DM3_IsVectorArgument(v)
        End If

    ElseIf IsArray(v) Then

        DM3_IsMultiCellNonVector = _
            (DM3_ArrayCount(v) > 1) And _
            Not DM3_IsVectorArgument(v)

    End If

    Exit Function

EH:
    DM3_IsMultiCellNonVector = True

End Function


Private Function DM3_IsVectorArgument( _
    ByVal v As Variant) As Boolean

    Dim rowsCount As Long
    Dim colsCount As Long

    On Error GoTo EH

    If IsObject(v) Then

        If TypeName(v) = "Range" Then

            DM3_IsVectorArgument = _
                (v.Cells.CountLarge > 1) And _
                (v.Rows.count = 1 Or v.Columns.count = 1)

            Exit Function

        End If

        Exit Function

    End If

    If Not IsArray(v) Then Exit Function

    rowsCount = UBound(v, 1) - LBound(v, 1) + 1

    On Error Resume Next
    Err.Clear

    colsCount = UBound(v, 2) - LBound(v, 2) + 1

    If Err.Number <> 0 Then
        Err.Clear
        On Error GoTo EH

        DM3_IsVectorArgument = True
        Exit Function
    End If

    On Error GoTo EH

    DM3_IsVectorArgument = _
        (rowsCount = 1 Or colsCount = 1)

    Exit Function

EH:
    DM3_IsVectorArgument = False

End Function



Private Function DM3_IsHorizontalArgument( _
    ByVal v As Variant) As Boolean

    Dim rowsCount As Long
    Dim colsCount As Long

    On Error GoTo EH

    DM3_IsHorizontalArgument = False

    If IsObject(v) Then

        If TypeName(v) = "Range" Then

            DM3_IsHorizontalArgument = _
                (v.Rows.count = 1 And v.Columns.count > 1)

        End If

        Exit Function

    End If

    If Not IsArray(v) Then Exit Function

    rowsCount = UBound(v, 1) - LBound(v, 1) + 1

    Err.Clear

    On Error Resume Next

    colsCount = UBound(v, 2) - LBound(v, 2) + 1

    If Err.Number <> 0 Then

        Err.Clear
        On Error GoTo EH

        DM3_IsHorizontalArgument = False
        Exit Function

    End If

    On Error GoTo EH

    DM3_IsHorizontalArgument = _
        (rowsCount = 1 And colsCount > 1)

    Exit Function

EH:

    DM3_IsHorizontalArgument = False

End Function


Private Function DM3_GetDayLimit( _
    ByVal v As Variant) As Long

    Dim values As Variant
    Dim i As Long
    Dim n As Long
    Dim maxDay As Long

    On Error GoTo EH

    If DM3_IsAll(v) Then Exit Function

    values = DM3_Flatten(v)

    For i = LBound(values) To UBound(values)

        If Not IsError(values(i)) Then

            n = DM3_ToLong(values(i))

            If n >= 1 And n <= 31 Then
                If n > maxDay Then maxDay = n
            End If

        End If

    Next i

    DM3_GetDayLimit = maxDay
    Exit Function

EH:
    DM3_GetDayLimit = 0

End Function

Private Function DM3_TransposeMatrix( _
    ByRef source As Variant) As Variant

    Dim result() As Variant
    Dim r As Long
    Dim c As Long

    Dim lb1 As Long
    Dim ub1 As Long
    Dim lb2 As Long
    Dim ub2 As Long

    On Error GoTo EH

    If Not IsArray(source) Then GoTo EH

    lb1 = LBound(source, 1)
    ub1 = UBound(source, 1)

    lb2 = LBound(source, 2)
    ub2 = UBound(source, 2)

    ReDim result(lb2 To ub2, lb1 To ub1)

    For r = lb1 To ub1
        For c = lb2 To ub2
            result(c, r) = source(r, c)
        Next c
    Next r

    DM3_TransposeMatrix = result
    Exit Function

EH:
    DM3_TransposeMatrix = CVErr(xlErrValue)

End Function

'========================================================
' INDEX HELPERS
'========================================================

Private Sub DM3_AddIndex( _
    ByVal dict As Object, _
    ByVal key As String, _
    ByVal indexValue As Long)

    Dim indexes As Collection

    If dict.Exists(key) Then

        Set indexes = dict(key)

    Else

        Set indexes = New Collection
        dict.Add key, indexes

    End If

    indexes.Add indexValue

End Sub

Private Function DM3_ToLong(ByVal v As Variant) As Long

    Dim s As String
    Dim d As Double

    On Error GoTo EH

    If IsError(v) Then Exit Function
    If IsNull(v) Then Exit Function
    If isEmpty(v) Then Exit Function

    s = Trim$(DM3_Text(v))

    If Len(s) = 0 Then Exit Function
    If Not IsNumeric(s) Then Exit Function

    d = CDbl(s)

    If d <> Fix(d) Then Exit Function
    If d < -2147483648# Or d > 2147483647# Then Exit Function

    DM3_ToLong = CLng(d)
    Exit Function

EH:
    DM3_ToLong = 0

End Function


'========================================================
' ARRAY HELPERS
'========================================================

Private Function DM3_Flatten(ByVal v As Variant) As Variant

    Dim result() As Variant

    Dim r As Long
    Dim c As Long
    Dim n As Long

    Dim lb1 As Long
    Dim ub1 As Long
    Dim lb2 As Long
    Dim ub2 As Long

    If IsObject(v) Then

        If TypeName(v) = "Range" Then
            v = v.Value2
        End If

    End If

    If Not IsArray(v) Then

        ReDim result(1 To 1)
        result(1) = v

        DM3_Flatten = result
        Exit Function

    End If

    ' Try a two-dimensional array first.
    On Error GoTo OneDimensional

    lb1 = LBound(v, 1)
    ub1 = UBound(v, 1)

    lb2 = LBound(v, 2)
    ub2 = UBound(v, 2)

    ReDim result(1 To (ub1 - lb1 + 1) * (ub2 - lb2 + 1))

    n = 0

    For r = lb1 To ub1

        For c = lb2 To ub2

            n = n + 1
            result(n) = v(r, c)

        Next c

    Next r

    DM3_Flatten = result
    Exit Function

OneDimensional:

    Err.Clear
    On Error GoTo EH

    lb1 = LBound(v, 1)
    ub1 = UBound(v, 1)

    ReDim result(1 To ub1 - lb1 + 1)

    For r = lb1 To ub1

        result(r - lb1 + 1) = v(r)

    Next r

    DM3_Flatten = result
    Exit Function

EH:

    ReDim result(1 To 1)
    result(1) = Empty

    DM3_Flatten = result

End Function

Private Function DM3_ScalarText(ByVal v As Variant) As String

    On Error GoTo EH

    If IsError(v) Then Exit Function

    If IsObject(v) Then

        If TypeName(v) = "Range" Then

            If v.Cells.CountLarge <> 1 Then Exit Function

            v = v.Cells(1, 1).Value2

        Else

            Exit Function

        End If

    ElseIf IsArray(v) Then

        If DM3_ArrayCount(v) <> 1 Then Exit Function

        v = DM3_FirstElement(v)

    End If

    If IsError(v) Then Exit Function

    DM3_ScalarText = DM3_Text(v)

    If DM3_IsAll(DM3_ScalarText) Then
        DM3_ScalarText = vbNullString
    End If

    Exit Function

EH:
    DM3_ScalarText = vbNullString

End Function


Private Function DM3_ScalarLong(ByVal v As Variant) As Long

    On Error GoTo EH

    If IsError(v) Then Exit Function

    If IsObject(v) Then

        If TypeName(v) = "Range" Then

            If v.Cells.CountLarge <> 1 Then Exit Function

            v = v.Cells(1, 1).Value2

        Else

            Exit Function

        End If

    ElseIf IsArray(v) Then

        If DM3_ArrayCount(v) <> 1 Then Exit Function

        v = DM3_FirstElement(v)

    End If

    If IsError(v) Then Exit Function

    DM3_ScalarLong = DM3_ToLong(v)

    Exit Function

EH:
    DM3_ScalarLong = 0

End Function

Private Function DM3_FirstElement(ByVal v As Variant) As Variant

    Dim lb1 As Long
    Dim lb2 As Long

    On Error GoTo EH

    If IsObject(v) Then

        If TypeName(v) = "Range" Then

            If v.Cells.CountLarge = 0 Then GoTo EH

            DM3_FirstElement = v.Cells(1, 1).Value2
            Exit Function

        End If

        GoTo EH

    End If

    If Not IsArray(v) Then

        DM3_FirstElement = v
        Exit Function

    End If

    On Error Resume Next
    Err.Clear

    lb1 = LBound(v, 1)
    lb2 = LBound(v, 2)

    If Err.Number = 0 Then

        On Error GoTo EH

        DM3_FirstElement = v(lb1, lb2)
        Exit Function

    End If

    Err.Clear
    On Error GoTo EH

    DM3_FirstElement = v(LBound(v, 1))

    Exit Function

EH:

    DM3_FirstElement = Empty

End Function


' Counts all elements in 1D and 2D arrays.
Private Function DM3_ArrayCount(ByVal v As Variant) As Long

    Dim lb1 As Long
    Dim ub1 As Long

    Dim lb2 As Long
    Dim ub2 As Long

    On Error GoTo EH

    If Not IsArray(v) Then

        DM3_ArrayCount = 1
        Exit Function

    End If

    lb1 = LBound(v, 1)
    ub1 = UBound(v, 1)

    ' Try the second dimension.
    Err.Clear
    On Error Resume Next

    lb2 = LBound(v, 2)
    ub2 = UBound(v, 2)

    If Err.Number = 0 Then

        DM3_ArrayCount = _
            (ub1 - lb1 + 1) * (ub2 - lb2 + 1)

    Else

        Err.Clear

        DM3_ArrayCount = ub1 - lb1 + 1

    End If

    On Error GoTo 0
    Exit Function

EH:

    DM3_ArrayCount = 0

End Function

' Correctly detects All without treating multi-cell arrays as All.
Private Function DM3_IsAll(ByVal v As Variant) As Boolean

    Dim s As String
    Dim elementCount As Long

    On Error GoTo EH

    If IsObject(v) Then

        If TypeName(v) = "Range" Then

            If v.Cells.CountLarge <> 1 Then Exit Function

            v = v.Cells(1, 1).Value2

        Else

            Exit Function

        End If

    End If

    If IsError(v) Then Exit Function
    If IsNull(v) Then Exit Function

    If IsArray(v) Then

        elementCount = DM3_ArrayCount(v)

        If elementCount = 0 Then
            DM3_IsAll = True
            Exit Function
        ElseIf elementCount > 1 Then
            Exit Function
        End If

        v = DM3_FirstElement(v)

    End If

    s = DM3_Text(v)

    DM3_IsAll = ( _
        Len(s) = 0 Or _
        s = "*" Or _
        s = ChrW(1607) & ChrW(1605) & ChrW(1607) Or _
        s = ChrW(1607) & ChrW(1605) & ChrW(1607) & _
            ChrW(32) & ChrW(1605) & ChrW(1608) & _
            ChrW(1575) & ChrW(1585) & ChrW(1583) Or _
        s = ChrW(1578) & ChrW(1605) & ChrW(1575) & _
            ChrW(1605) Or _
        StrComp(s, "All", vbTextCompare) = 0)

    Exit Function

EH:
    DM3_IsAll = False

End Function

'========================================================
' TEXT NORMALIZATION
'========================================================

Private Function DM3_Text(ByVal v As Variant) As String
    DM3_Text = IRP_NormalizeText(v)
End Function


Private Function DM3_NormalizeBase(ByVal v As Variant) As String

    Dim s As String

    s = DM3_Text(v)

    Select Case s

        Case ChrW(1705) & ChrW(1604) & ChrW(1740) & _
             ChrW(1606) & ChrW(1705) & ChrW(1585), _
             ChrW(1705) & ChrW(1604) & ChrW(1740) & _
             ChrW(1606) & ChrW(1705) & ChrW(1585) & _
             ChrW(32) & ChrW(1585) & ChrW(1740) & _
             ChrW(1580) & ChrW(1705) & ChrW(1578), _
             ChrW(1705) & ChrW(1604) & ChrW(1740) & _
             ChrW(1606) & ChrW(1705) & ChrW(1585) & _
             ChrW(32) & ChrW(40) & ChrW(1585) & _
             ChrW(1740) & ChrW(1580) & ChrW(1705) & _
             ChrW(1578) & ChrW(41)

            s = ChrW(1705) & ChrW(1604) & ChrW(1740) & _
                ChrW(1606) & ChrW(1705) & ChrW(1585) & _
                ChrW(32) & ChrW(40) & ChrW(1585) & _
                ChrW(1740) & ChrW(1580) & ChrW(1705) & _
                ChrW(1578) & ChrW(41)

    End Select

    DM3_NormalizeBase = s

End Function

'========================================================
' NUMBER / BOOLEAN CONVERSION
'========================================================

Private Function DM3_Number(ByVal v As Variant) As Double

    On Error GoTo EH

    If IsError(v) Then Exit Function
    If IsNull(v) Then Exit Function
    If isEmpty(v) Then Exit Function

    If IsNumeric(v) Then
        DM3_Number = CDbl(v)
    End If

    Exit Function

EH:
    DM3_Number = 0

End Function



Private Function DM3_Boolean(ByVal v As Variant) As Boolean

    Dim s As String

    On Error GoTo EH

    If IsError(v) Then Exit Function
    If IsNull(v) Then Exit Function
    If isEmpty(v) Then Exit Function

    If VarType(v) = vbBoolean Then
        DM3_Boolean = CBool(v)
        Exit Function
    End If

    If IsNumeric(v) Then
        DM3_Boolean = (CDbl(v) <> 0)
        Exit Function
    End If

    s = UCase$(Trim$(CStr(v)))

    DM3_Boolean = (s = "TRUE")

    Exit Function

EH:
    DM3_Boolean = False

End Function


'========================================================
' CACHE CONTROL
'========================================================

Public Sub DM3_ClearCache()

    DM3_Loaded = False
    DM3_Count = 0
    DM3_LastError = vbNullString

    Erase DM3_DateValue

    Erase DM3_Device
    Erase DM3_BaseKey
    Erase DM3_Contractor
    Erase DM3_DeviceType
    Erase DM3_RowType
    Erase DM3_WorkType
    Erase DM3_Step

    Erase DM3_IsWeightCarrier

    Erase DM3_Year
    Erase DM3_Month
    Erase DM3_Day

    Erase DM3_Services
    Erase DM3_Weight
    Erase DM3_WeightAmount

    Erase DM3_RegularHours
    Erase DM3_RegularAmount

    Erase DM3_OvertimeHours
    Erase DM3_OvertimeAmount

    Erase DM3_SpecialHours
    Erase DM3_SpecialAmount

    Erase DM3_HourAmount

End Sub

Public Sub irpRefreshDailyWeightDM3()

    Dim ok As Boolean

    DM3_ClearCache
    ok = DM3_LoadData(True)

    If ok Then

        MsgBox "Data loaded successfully." & vbCrLf & _
               "Records: " & Format$(DM3_Count, "#,##0"), _
               vbInformation

    Else

        MsgBox "Data loading failed:" & vbCrLf & _
               DM3_LastError, vbCritical

    End If

End Sub

Public Sub irpTestDailyWeightDM3()

    Dim ok As Boolean

    DM3_ClearCache
    ok = DM3_LoadData()

    If ok Then

        MsgBox "Data Model connection successful." & vbCrLf & _
               "Table: " & DM3_TABLE & vbCrLf & _
               "Records: " & Format$(DM3_Count, "#,##0"), _
               vbInformation

    Else

        MsgBox "Data Model loading failed:" & vbCrLf & _
               DM3_LastError, vbCritical

    End If

End Sub

Public Sub irpDebugDailyReportDM3()

    If Not DM3_EnsureLoaded() Then

        MsgBox DM3_LastError, vbCritical
        Exit Sub

    End If

    Debug.Print String(40, "-")
    Debug.Print "DM3 DATA MODEL ENGINE"
    Debug.Print "Loaded: "; DM3_Loaded
    Debug.Print "Records: "; DM3_Count
    Debug.Print String(40, "-")

    If DM3_Count > 0 Then

        Debug.Print "Device: "; DM3_Device(1)
        Debug.Print "Base: "; DM3_BaseKey(1)
        Debug.Print "Contractor: "; DM3_Contractor(1)
        Debug.Print "Device Type: "; DM3_DeviceType(1)
        Debug.Print "IsWeightCarrier: "; DM3_IsWeightCarrier(1)
        Debug.Print "Services: "; DM3_Services(1)
        Debug.Print "Weight: "; DM3_Weight(1)

    End If

End Sub

'========================================================
' HOURS FUNCTION HELPERS
'========================================================

Private Function DM3_HoursYearFilter(ByVal v As Variant) As Long

    Dim X As Variant
    Dim s As String
    Dim n As Long

    On Error GoTo InvalidYear

    If DM3_IsAll(v) Then Exit Function

    X = DM3_FirstElement(v)
    s = DM3_Text(X)

    If Len(s) = 0 Then Exit Function

    n = DM3_ToLong(X)

    If n > 0 Then
        DM3_HoursYearFilter = n
    Else
        DM3_HoursYearFilter = -1
    End If

    Exit Function

InvalidYear:
    DM3_HoursYearFilter = -1

End Function


Private Function DM3_HoursMonthFilter(ByVal v As Variant) As Long

    Dim X As Variant
    Dim s As String
    Dim parsed As Variant
    Dim n As Long

    On Error GoTo InvalidMonth

    If DM3_IsAll(v) Then Exit Function

    X = DM3_FirstElement(v)
    s = DM3_Text(X)

    If Len(s) = 0 Then Exit Function

    If IsNumeric(s) Then
        n = DM3_ToLong(X)
    Else
        parsed = irpMONTHNUM(s)
        n = DM3_ToLong(parsed)
    End If

    If n >= 1 And n <= 12 Then
        DM3_HoursMonthFilter = n
        Exit Function
    End If

InvalidMonth:
    DM3_HoursMonthFilter = -1

End Function


Private Function DM3_IsDeviceWildcard(ByVal v As Variant) As Boolean

    Dim s As String

    s = DM3_Text(v)

    If Len(s) = 0 Then Exit Function

    DM3_IsDeviceWildcard = DM3_IsAll(s)

End Function



'start irpgethours codes

'========================================================
' HOURS REPORT FUNCTION
' Uses DM3 Data Model Cache
' Returns Standard Excel Time Fraction
'========================================================
Public Function DM3_GetHoursCore( _
    ByVal pYear As Variant, _
    ByVal pMonth As Variant, _
    ByVal pDevice As Variant, _
    Optional ByVal pDay As Variant, _
    Optional ByVal pLabel As Variant, _
    Optional ByVal pType As Variant, _
    Optional ByVal pHourType As Variant) As Variant

    On Error GoTo EH

    Dim dayValue As Variant
    Dim labelValue As Variant
    Dim typeValue As Variant

    Dim yearFilter As Long
    Dim monthFilter As Long
    Dim hourMode As Long
    Dim hourTypeNumber As Double

    Dim dayValues As Variant
    Dim deviceValues As Variant

    Dim dayMap As Object
    Dim selectedDevices As Object
    Dim totals As Object

    Dim deviceRows As Boolean
    Dim allDevices As Boolean
    Dim hasType As Boolean
    Dim allDeviceInArray As Boolean
    Dim horizontalOutput As Boolean

    Dim deviceKey As String
    Dim labelFilter As String
    Dim typeFilter As String
    Dim dayKey As String
    Dim workType As String
    Dim normalWorkType As String

    Dim result() As Variant

    Dim inputCount As Long
    Dim i As Long
    Dim k As Long
    Dim outputIndex As Long

    Dim valueToAdd As Double
    Dim totalAll As Double

    Dim Item As Variant
    Dim errNumber As Long
    Dim errDescription As String
    Dim hourTypeText As String

    '----------------------------------------------------
    ' Ensure cache is loaded
    '----------------------------------------------------

    If Not DM3_EnsureLoaded() Then
        DM3_GetHoursCore = CVErr(xlErrValue)
        Exit Function
    End If

    '----------------------------------------------------
    ' Normal work type
    '----------------------------------------------------

    normalWorkType = _
        ChrW(1593) & ChrW(1575) & _
        ChrW(1583) & ChrW(1740)

    '----------------------------------------------------
    ' Hour type
    ' 0 = Regular
    ' 1 = Overtime
    ' Default = Both
    '----------------------------------------------------

    hourMode = 2

    If Not IsMissing(pHourType) Then

        If IsObject(pHourType) Or IsArray(pHourType) Then
            DM3_GetHoursCore = CVErr(xlErrNA)
            Exit Function
        End If

        If IsError(pHourType) Then
            DM3_GetHoursCore = CVErr(xlErrNA)
            Exit Function
        End If

        If IsNull(pHourType) Then
            DM3_GetHoursCore = CVErr(xlErrNA)
            Exit Function
        End If

        If Not isEmpty(pHourType) Then

            If Len(DM3_Text(pHourType)) > 0 Then

                If Not IsNumeric(pHourType) Then
                    DM3_GetHoursCore = CVErr(xlErrNA)
                    Exit Function
                End If

                hourTypeNumber = CDbl(pHourType)

                If hourTypeNumber = 0 Then
                    hourMode = 0
                ElseIf hourTypeNumber = 1 Then
                    hourMode = 1
                Else
                    DM3_GetHoursCore = CVErr(xlErrNA)
                    Exit Function
                End If

            End If

        End If

    End If

    '----------------------------------------------------
    ' Optional arguments
    '----------------------------------------------------

    If IsMissing(pDay) Then
        dayValue = Empty
    ElseIf IsObject(pDay) Then
        Set dayValue = pDay
    Else
        dayValue = pDay
    End If

    If IsMissing(pLabel) Then
        labelValue = Empty
    ElseIf IsObject(pLabel) Then
        Set labelValue = pLabel
    Else
        labelValue = pLabel
    End If

    If IsMissing(pType) Then
        typeValue = Empty
    ElseIf IsObject(pType) Then
        Set typeValue = pType
    Else
        typeValue = pType
    End If

    '----------------------------------------------------
    ' Date filters
    '----------------------------------------------------

    yearFilter = DM3_HoursYearFilter(pYear)
    monthFilter = DM3_HoursMonthFilter(pMonth)

    labelFilter = DM3_ScalarText(labelValue)
    typeFilter = DM3_ScalarText(typeValue)

    hasType = (Len(typeFilter) > 0)

    '----------------------------------------------------
    ' Prepare day filter
    '----------------------------------------------------

    Set dayMap = CreateObject("Scripting.Dictionary")
    dayMap.CompareMode = vbBinaryCompare

    If Not DM3_IsAll(dayValue) Then

        dayValues = DM3_Flatten(dayValue)

        For k = LBound(dayValues) To UBound(dayValues)

            outputIndex = DM3_ToLong(dayValues(k))

            If outputIndex >= 1 And outputIndex <= 31 Then

                dayKey = CStr(outputIndex)

                If Not dayMap.Exists(dayKey) Then
                    dayMap.Add dayKey, True
                End If

            End If

        Next k

    End If

    '----------------------------------------------------
    ' Identify device input shape
    '----------------------------------------------------

    deviceRows = False

    If IsObject(pDevice) Then

        If TypeName(pDevice) <> "Range" Then
            DM3_GetHoursCore = CVErr(xlErrValue)
            Exit Function
        End If

        If pDevice.Cells.CountLarge > 1 Then
            If Not DM3_IsVectorArgument(pDevice) Then
                DM3_GetHoursCore = CVErr(xlErrValue)
                Exit Function
            End If
            deviceRows = True
        End If

    ElseIf IsArray(pDevice) Then

        If DM3_ArrayCount(pDevice) > 1 Then
            If Not DM3_IsVectorArgument(pDevice) Then
                DM3_GetHoursCore = CVErr(xlErrValue)
                Exit Function
            End If
            deviceRows = True
        End If

    End If

    deviceValues = DM3_Flatten(pDevice)

    inputCount = UBound(deviceValues) - _
                 LBound(deviceValues) + 1

    If deviceRows Then
        allDevices = False
    Else
        allDevices = DM3_IsAll(pDevice)
    End If
    
    horizontalOutput = False

    If deviceRows Then
        horizontalOutput = DM3_IsHorizontalArgument(pDevice)
    End If

    '----------------------------------------------------
    ' Build selected device dictionary
    '----------------------------------------------------

    Set selectedDevices = CreateObject("Scripting.Dictionary")
    selectedDevices.CompareMode = vbBinaryCompare

    allDeviceInArray = False

    If allDevices Then

        For i = 1 To DM3_Count

            deviceKey = DM3_Device(i)

            If Len(deviceKey) > 0 Then

                If Not selectedDevices.Exists(deviceKey) Then
                    selectedDevices.Add deviceKey, True
                End If

            End If

        Next i

    Else

        For k = LBound(deviceValues) To UBound(deviceValues)

            deviceKey = DM3_Text(deviceValues(k))

            If DM3_IsDeviceWildcard(deviceKey) Then

                allDeviceInArray = True

            ElseIf Len(deviceKey) > 0 Then

                If Not selectedDevices.Exists(deviceKey) Then
                    selectedDevices.Add deviceKey, True
                End If

            End If

        Next k

        If allDeviceInArray Then

            For i = 1 To DM3_Count

                deviceKey = DM3_Device(i)

                If Len(deviceKey) > 0 Then

                    If Not selectedDevices.Exists(deviceKey) Then
                        selectedDevices.Add deviceKey, True
                    End If

                End If

            Next i

        End If

    End If

    '----------------------------------------------------
    ' Initialize totals
    '----------------------------------------------------

    Set totals = CreateObject("Scripting.Dictionary")
    totals.CompareMode = vbBinaryCompare

    For Each Item In selectedDevices.Keys
        totals.Add CStr(Item), 0#
    Next Item

    '----------------------------------------------------
    ' Process Data Model records
    '----------------------------------------------------

    For i = 1 To DM3_Count

        deviceKey = DM3_Device(i)

        If Not totals.Exists(deviceKey) Then
            GoTo NextHourRecord
        End If

        ' Device type filter
        ' Only DM3_DeviceType is used here.

        If hasType Then

            If Not IRP_TextEquals(DM3_DeviceType(i), typeFilter) Then

                GoTo NextHourRecord

            End If

        End If

        ' Year filter

        If yearFilter <> 0 Then

            If DM3_Year(i) <> yearFilter Then
                GoTo NextHourRecord
            End If

        End If

        ' Month filter

        If monthFilter <> 0 Then

            If DM3_Month(i) <> monthFilter Then
                GoTo NextHourRecord
            End If

        End If

        ' Day filter

        If Not DM3_IsAll(dayValue) Then

            dayKey = CStr(DM3_Day(i))

            If Not dayMap.Exists(dayKey) Then
                GoTo NextHourRecord
            End If

        End If

        '------------------------------------------------
        ' Work label filter
        '------------------------------------------------

        workType = DM3_Text(DM3_WorkType(i))

        If Len(labelFilter) = 0 Then

            If Len(workType) > 0 Then

                If Not IRP_TextEquals(workType, normalWorkType) Then

                    GoTo NextHourRecord

                End If

            End If

        Else

            If Not IRP_TextEquals(workType, labelFilter) Then

                GoTo NextHourRecord

            End If

        End If

        '------------------------------------------------
        ' Calculate hours
        '------------------------------------------------

        Select Case hourMode

            Case 0

                valueToAdd = DM3_RegularHours(i)

            Case 1

                valueToAdd = DM3_OvertimeHours(i)

            Case 2

                valueToAdd = _
                    DM3_RegularHours(i) + _
                    DM3_OvertimeHours(i)

                If Len(labelFilter) > 0 Then

                    valueToAdd = _
                        valueToAdd + DM3_SpecialHours(i)

                End If

        End Select

        totals(deviceKey) = _
            DM3_Number(totals(deviceKey)) + valueToAdd

NextHourRecord:

    Next i

    '----------------------------------------------------
    ' Calculate grand total
    '----------------------------------------------------

    totalAll = 0#

    For Each Item In totals.Keys

        totalAll = totalAll + _
                   DM3_Number(totals(Item))

    Next Item

    '----------------------------------------------------
    ' Return results
    ' Excel time fraction = hours / 24
    '----------------------------------------------------

    If deviceRows Then

        If horizontalOutput Then

            ReDim result(1 To 1, 1 To inputCount)

        Else

            ReDim result(1 To inputCount, 1 To 1)

        End If

        For k = 1 To inputCount

            outputIndex = LBound(deviceValues) + k - 1

            deviceKey = DM3_Text(deviceValues(outputIndex))

            If DM3_IsDeviceWildcard(deviceKey) Then

                valueToAdd = totalAll

            ElseIf Len(deviceKey) = 0 Then

                valueToAdd = 0#

            ElseIf totals.Exists(deviceKey) Then

                valueToAdd = DM3_Number(totals(deviceKey))

            Else

                valueToAdd = 0#

            End If

            If horizontalOutput Then
                result(1, k) = valueToAdd / 24#
            Else
                result(k, 1) = valueToAdd / 24#
            End If

        Next k

        DM3_GetHoursCore = result

    ElseIf allDevices Then

        DM3_GetHoursCore = totalAll / 24#

    Else

        deviceKey = DM3_Text(deviceValues(LBound(deviceValues)))

        If totals.Exists(deviceKey) Then

            DM3_GetHoursCore = _
                DM3_Number(totals(deviceKey)) / 24#

        Else

            DM3_GetHoursCore = 0#

        End If

    End If

    Exit Function

EH:

    errNumber = Err.Number
    errDescription = Err.Description

    If IsMissing(pHourType) Then
        hourTypeText = "<Missing>"
    Else
        hourTypeText = DM3_Text(pHourType)
    End If

    DMError_SetContext "CalculateHours", DM3_TABLE, "HourType", hourTypeText
    DMError_PushTrace "DM3_GetHoursCore <- DM3_EnsureLoaded / HoursAggregation"
    Call DMError_LogDetailed( _
        "modDailyWeightEngine", "DM3_GetHoursCore", "IRP-E-005", _
        errNumber, errDescription, "CalculateHours", DM3_TABLE, _
        "HourType", hourTypeText)

    DM3_GetHoursCore = CVErr(xlErrValue)

End Function

Private Function DM3_TestDeviceKey() As String
    DM3_TestDeviceKey = ChrW(1705) & ChrW(1583) & " " & "1" & "1" & "9" & "-" & ChrW(1604) & ChrW(1608) & ChrW(1583) & ChrW(1585) & " " & "L" & "G" & "9" & "5" & "6" & " " & ChrW(1582) & ChrW(1587) & ChrW(1585) & ChrW(1608) & ChrW(1610)
End Function


Public Sub Test_Hour_Array_Direction()

    Dim a(1 To 1, 1 To 2) As Variant
    Dim b(1 To 2, 1 To 1) As Variant

    Dim H As Variant
    Dim v As Variant

    a(1, 1) = DM3_TestDeviceKey()
    a(1, 2) = DM3_TestDeviceKey()

    b(1, 1) = DM3_TestDeviceKey()
    b(2, 1) = DM3_TestDeviceKey()

    H = irpGetHours(1405, 8, a)
    v = irpGetHours(1405, 8, b)

    MsgBox _
        "Horizontal: " & UBound(H, 1) & " x " & UBound(H, 2) & vbCrLf & _
        "Vertical: " & UBound(v, 1) & " x " & UBound(v, 2), _
        vbInformation

End Sub

Public Sub Test_irpGetHours_Array()

    On Error GoTo EH

    Dim v As Variant
    Dim H As Variant
    Dim msg As String
    Dim i As Long

    v = irpGetHours(1405, 8, Array( _
        DM3_TestDeviceKey(), _
        DM3_TestDeviceKey()))

    msg = "Horizontal input:" & vbCrLf
    msg = msg & "IsArray = " & IsArray(v) & vbCrLf

    If IsArray(v) Then

        For i = LBound(v, 1) To UBound(v, 1)
            msg = msg & v(i, 1) & vbCrLf
        Next i

    End If

    H = irpGetHours(1405, 8, _
        Application.Transpose(Array( _
        DM3_TestDeviceKey(), _
        DM3_TestDeviceKey())))

    msg = msg & vbCrLf & "Vertical input:" & vbCrLf
    msg = msg & "IsArray = " & IsArray(H) & vbCrLf

    If IsArray(H) Then

        For i = LBound(H, 1) To UBound(H, 1)
            msg = msg & H(i, 1) & vbCrLf
        Next i

    End If

    MsgBox msg, vbInformation, "irpGetHours Test"
    Exit Sub

EH:

    MsgBox "Error " & Err.Number & vbCrLf & _
           Err.Description, vbCritical, "Test Error"

End Sub
