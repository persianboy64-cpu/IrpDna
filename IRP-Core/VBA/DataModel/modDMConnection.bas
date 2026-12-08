
Option Explicit

'=========================================================
' MODULE: modDMConnection
'
' PURPOSE:
'   General Data Model connection and metadata engine.
'
' RESPONSIBILITIES:
'   1. Access the Excel Data Model connection.
'   2. Execute DAX queries.
'   3. Return query data dynamically.
'   4. Discover model tables dynamically.
'   5. Discover table columns dynamically.
'   6. Find columns by name, not by fixed position.
'
' EXCLUDED:
'   - Data caching
'   - Business calculations
'   - Weight / Hours / Fuel engines
'=========================================================


'=========================================================
' 1. INTERNAL CONNECTION ACCESS
'=========================================================

Private Function DM_GetConnection() As Object

    Dim cn As Object

    Set cn = ThisWorkbook.Model _
                         .DataModelConnection _
                         .ModelConnection _
                         .ADOConnection

    If cn Is Nothing Then
        Err.Raise vbObjectError + 1001, _
                  "DM_GetConnection", _
                  "Data Model connection is unavailable."
    End If

    If cn.State = 0 Then
        Err.Raise vbObjectError + 1002, _
                  "DM_GetConnection", _
                  "Data Model connection is closed."
    End If

    Set DM_GetConnection = cn

End Function


'=========================================================
' 2. EXECUTE DAX
'=========================================================

Public Sub DM_ExecuteDax( _
    ByVal DaxQuery As String, _
    ByRef ResultData As Variant, _
    ByRef ColumnNames As Variant, _
    ByRef ColumnTypes As Variant, _
    ByRef RowCount As Long, _
    ByRef ColumnCount As Long, _
    ByRef ErrorText As String)

    Dim cn As Object
    Dim rs As Object
    Dim RawData As Variant

    Dim i As Long
    Dim r As Long

    On Error GoTo ErrorHandler

    ResultData = Empty
    ColumnNames = Empty
    ColumnTypes = Empty

    RowCount = 0
    ColumnCount = 0
    ErrorText = vbNullString

    If Len(Trim$(DaxQuery)) = 0 Then
        Err.Raise vbObjectError + 1010, _
                  "DM_ExecuteDax", _
                  "DAX query is empty."
    End If

    Set cn = DM_GetConnection()

    Set rs = cn.Execute(DaxQuery)

    ColumnCount = rs.Fields.Count

    If ColumnCount > 0 Then

        ReDim ColumnNames(1 To ColumnCount)
        ReDim ColumnTypes(1 To ColumnCount)

        For i = 1 To ColumnCount

            ColumnNames(i) = CStr(rs.Fields(i - 1).name)

            ColumnTypes(i) = CLng(rs.Fields(i - 1).Type)

        Next i

    End If

    If rs.EOF Then GoTo CleanExit

    RawData = rs.GetRows

    RowCount = UBound(RawData, 2) + 1
    ColumnCount = UBound(RawData, 1) + 1

    ReDim ResultData(1 To RowCount, 1 To ColumnCount)

    For r = 1 To RowCount

        For i = 1 To ColumnCount

            ResultData(r, i) = RawData(i - 1, r - 1)

        Next i

    Next r

CleanExit:

    On Error Resume Next

    If Not rs Is Nothing Then
        If rs.State <> 0 Then rs.Close
    End If

    Set rs = Nothing
    Set cn = Nothing

    On Error GoTo 0

    Exit Sub

ErrorHandler:

    ErrorText = Err.Number & " - " & Err.Description

    ResultData = Empty
    ColumnNames = Empty
    ColumnTypes = Empty

    RowCount = 0
    ColumnCount = 0

    Resume CleanExit

End Sub


'=========================================================
' 3. INTERNAL TABLE DISCOVERY
'=========================================================

Private Function DM_FindModelTable( _
    ByVal TableName As String) As Object

    Dim mdl As Object
    Dim tbls As Object
    Dim mt As Object

    If Len(Trim$(TableName)) = 0 Then Exit Function

    Set mdl = ThisWorkbook.Model
    Set tbls = mdl.ModelTables

    For Each mt In tbls

        If StrComp( _
            Trim$(CStr(mt.name)), _
            Trim$(TableName), _
            vbTextCompare) = 0 Then

            Set DM_FindModelTable = mt
            Exit Function

        End If

    Next mt

End Function


'=========================================================
' 4. GET MODEL TABLE COUNT
'=========================================================

Public Function DM_GetModelTableCount() As Long

    Dim tbls As Object

    Set tbls = ThisWorkbook.Model.ModelTables

    DM_GetModelTableCount = tbls.Count

End Function


'=========================================================
' 5. GET MODEL TABLE NAMES
'=========================================================

Public Function DM_GetModelTableNames() As Variant

    Dim tbls As Object
    Dim mt As Object

    Dim Names() As Variant
    Dim i As Long

    Set tbls = ThisWorkbook.Model.ModelTables

    If tbls.Count = 0 Then Exit Function

    ReDim Names(1 To tbls.Count)

    i = 0

    For Each mt In tbls

        i = i + 1
        Names(i) = CStr(mt.name)

    Next mt

    DM_GetModelTableNames = Names

End Function


'=========================================================
' 6. CHECK TABLE EXISTENCE
'=========================================================

Public Function DM_TableExists( _
    ByVal TableName As String) As Boolean

    Dim mt As Object

    Set mt = DM_FindModelTable(TableName)

    DM_TableExists = Not (mt Is Nothing)

    Set mt = Nothing

End Function


'=========================================================
' 7. GET TABLE COLUMN COUNT
'=========================================================

Public Function DM_GetModelColumnCount( _
    ByVal TableName As String) As Long

    Dim mt As Object
    Dim cols As Object

    Set mt = DM_FindModelTable(TableName)

    If mt Is Nothing Then

        Err.Raise vbObjectError + 1020, _
                  "DM_GetModelColumnCount", _
                  "Model table not found: " & TableName

    End If

    Set cols = mt.ModelTableColumns

    DM_GetModelColumnCount = cols.Count

    Set cols = Nothing
    Set mt = Nothing

End Function


'=========================================================
' 8. GET TABLE COLUMN NAMES
'=========================================================

Public Function DM_GetModelColumnNames( _
    ByVal TableName As String) As Variant

    Dim mt As Object
    Dim cols As Object
    Dim mc As Object

    Dim Names() As Variant
    Dim i As Long

    Set mt = DM_FindModelTable(TableName)

    If mt Is Nothing Then

        Err.Raise vbObjectError + 1030, _
                  "DM_GetModelColumnNames", _
                  "Model table not found: " & TableName

    End If

    Set cols = mt.ModelTableColumns

    If cols.Count = 0 Then GoTo CleanExit

    ReDim Names(1 To cols.Count)

    i = 0

    For Each mc In cols

        i = i + 1
        Names(i) = CStr(mc.name)

    Next mc

    DM_GetModelColumnNames = Names

CleanExit:

    Set mc = Nothing
    Set cols = Nothing
    Set mt = Nothing

End Function


'=========================================================
' 9. FIND COLUMN INDEX BY NAME
'=========================================================


'=========================================================
' NORMALIZE TEXT FOR PERSIAN / ARABIC COMPARISON
'=========================================================

Private Function DM_NormalizeName( _
    ByVal Value As String) As String

    Dim S As String
    Dim Result As String
    Dim Ch As String

    Dim i As Long

    S = Trim$(Value)

    Result = vbNullString

    For i = 1 To Len(S)

        Ch = Mid$(S, i, 1)

        Select Case AscW(Ch)

            Case 1610
                Ch = ChrW(1740)

            Case 1603
                Ch = ChrW(1705)

            Case 160
                Ch = " "

            Case 9, 10, 13
                Ch = " "

        End Select

        If Ch <> " " Or _
           (Len(Result) > 0 And Right$(Result, 1) <> " ") Then

            Result = Result & Ch

        End If

    Next i

    DM_NormalizeName = LCase$(Trim$(Result))

End Function


'=========================================================
' FIND COLUMN INDEX BY NORMALIZED NAME
'=========================================================

Public Function DM_GetColumnIndex( _
    ByVal ColumnNames As Variant, _
    ByVal RequestedName As String) As Long

    Dim i As Long
    Dim TargetName As String
    Dim CurrentName As String

    DM_GetColumnIndex = 0

    If Not IsArray(ColumnNames) Then Exit Function

    TargetName = DM_NormalizeName(RequestedName)

    If Len(TargetName) = 0 Then Exit Function

    For i = LBound(ColumnNames) To UBound(ColumnNames)

        CurrentName = DM_NormalizeName( _
                            CStr(ColumnNames(i)))

        If StrComp( _
            CurrentName, _
            TargetName, _
            vbTextCompare) = 0 Then

            DM_GetColumnIndex = i
            Exit Function

        End If

    Next i

End Function


'=========================================================
' 10. CHECK COLUMN EXISTENCE
'=========================================================

Public Function DM_ColumnExists( _
    ByVal TableName As String, _
    ByVal ColumnName As String) As Boolean

    Dim Names As Variant

    Names = DM_GetModelColumnNames(TableName)

    DM_ColumnExists = _
        (DM_GetColumnIndex(Names, ColumnName) > 0)

End Function


'=========================================================
' 11. GET VALUE BY COLUMN NAME
'=========================================================

Public Function DM_GetColumnValue( _
    ByRef Data As Variant, _
    ByVal RowIndex As Long, _
    ByVal ColumnNames As Variant, _
    ByVal RequestedName As String) As Variant

    Dim ColumnIndex As Long

    If Not IsArray(Data) Then

        Err.Raise vbObjectError + 1040, _
                  "DM_GetColumnValue", _
                  "Data is not an array."

    End If

    ColumnIndex = DM_GetColumnIndex( _
                        ColumnNames, _
                        RequestedName)

    If ColumnIndex = 0 Then

        Err.Raise vbObjectError + 1041, _
                  "DM_GetColumnValue", _
                  "Required column not found: " & RequestedName

    End If

    If RowIndex < LBound(Data, 1) Or _
       RowIndex > UBound(Data, 1) Then

        Err.Raise vbObjectError + 1042, _
                  "DM_GetColumnValue", _
                  "Row index is outside the data range."

    End If

    DM_GetColumnValue = Data(RowIndex, ColumnIndex)

End Function



Public Sub DM_TestCacheColumns()

    Dim Names As Variant
    Dim i As Long
    Dim j As Long
    Dim S As String
    Dim Codes As String

    Names = DMCache_GetColumnNames("qFactDailyWeight")

    Debug.Print String$(60, "-")
    Debug.Print "CACHE COLUMN NAMES"
    Debug.Print String$(60, "-")

    For i = LBound(Names) To UBound(Names)

        S = CStr(Names(i))
        Codes = vbNullString

        For j = 1 To Len(S)
            Codes = Codes & AscW(Mid$(S, j, 1)) & " "
        Next j

        Debug.Print i & " | [" & S & "] | Length: " & Len(S)
        Debug.Print "Character codes: " & Codes

    Next i

    Debug.Print String$(60, "-")

End Sub
