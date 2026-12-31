Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Text.Json
Imports System.Threading
Imports Microsoft.Win32

Public Class Pair
    Public Property Folder As String = ""
    Public Property Rar As String = ""
    ''' <summary>Chosen compression, 0-5; -1 = like the archive.</summary>
    Public Property Level As Integer = -1
End Class

Public Class Settings
    Public Property Language As String = ""
    Public Property RarExe As String = ""
    Public Property TestAfter As Boolean = True
    Public Property CheckContents As Boolean = False
    Public Property ToRar As Boolean = True
    Public Property CheckUpdates As Boolean = True
    ''' <summary>Measured bytes per second for each kind of work, for the time estimates.</summary>
    Public Property Speeds As New Dictionary(Of String, Double)
    Public Property Pairs As New List(Of Pair)
    ''' <summary>The archive list.</summary>
    Public Property Jobs As New List(Of Job)

    Private Shared ReadOnly Property FilePath As String
        Get
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PackTwin", "settings.json")
        End Get
    End Property

    Public Shared Function Load() As Settings
        Try
            If File.Exists(FilePath) Then Return If(JsonSerializer.Deserialize(Of Settings)(File.ReadAllText(FilePath)), New Settings())
        Catch ex As Exception
        End Try
        Return New Settings()
    End Function

    Public Sub Save()
        Try
            Pairs.RemoveAll(Function(p) p Is Nothing) : Jobs.RemoveAll(Function(j) j Is Nothing)
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath))
            SyncLock Speeds : File.WriteAllText(FilePath, JsonSerializer.Serialize(Me, New JsonSerializerOptions With {.WriteIndented = True})) : End SyncLock
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    Public Sub Remember(folder As String, rar As String, level As Integer)
        Pairs.RemoveAll(Function(p) p.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase) AndAlso p.Rar.Equals(rar, StringComparison.OrdinalIgnoreCase))
        Pairs.Insert(0, New Pair With {.Folder = folder, .Rar = rar, .Level = level})
        If Pairs.Count > 12 Then Pairs.RemoveRange(12, Pairs.Count - 12)
        Save()
    End Sub
End Class

Public Module WinRar
    ''' <summary>Rar.exe of the installed WinRAR, or "".</summary>
    Public Function Find(saved As String) As String
        Dim tries As New List(Of String) From {saved}
        For Each view In {RegistryView.Registry64, RegistryView.Registry32}
            For Each hive In {RegistryHive.LocalMachine, RegistryHive.CurrentUser}
                Try
                    Using root = RegistryKey.OpenBaseKey(hive, view)
                        Using k = root.OpenSubKey("SOFTWARE\WinRAR")
                            tries.Add(Beside(TryCast(k?.GetValue("exe64"), String))) : tries.Add(Beside(TryCast(k?.GetValue("exe32"), String)))
                        End Using
                        Using k = root.OpenSubKey("SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\WinRAR.exe")
                            tries.Add(Beside(TryCast(k?.GetValue(""), String)))
                        End Using
                    End Using
                Catch ex As Exception
                End Try
            Next
        Next
        For Each v In {"ProgramW6432", "ProgramFiles", "ProgramFiles(x86)"}
            Dim p = Environment.GetEnvironmentVariable(v)
            If p <> "" Then tries.Add(Path.Combine(p, "WinRAR", "Rar.exe"))
        Next
        Return If(tries.FirstOrDefault(Function(t) t <> "" AndAlso File.Exists(t)), "")
    End Function

    Private Function Beside(winrarExe As String) As String
        If winrarExe = "" Then Return ""
        Try
            Return Path.Combine(Path.GetDirectoryName(winrarExe.Trim(""""c)), "Rar.exe")
        Catch ex As ArgumentException
            Return ""
        End Try
    End Function
End Module

Public Module RecycleBin
    <StructLayout(LayoutKind.Sequential, CharSet:=CharSet.Unicode)>
    Private Structure SHFILEOPSTRUCT
        Public hwnd As IntPtr
        Public wFunc As UInteger
        Public pFrom As IntPtr
        Public pTo As IntPtr
        Public fFlags As UShort
        Public fAnyOperationsAborted As Integer
        Public hNameMappings As IntPtr
        Public lpszProgressTitle As IntPtr
    End Structure
    <DllImport("shell32.dll", CharSet:=CharSet.Unicode)>
    Private Function SHFileOperationW(ByRef op As SHFILEOPSTRUCT) As Integer
    End Function

    Public Function Has(path As String) As Boolean
        Try
            Return New DriveInfo(IO.Path.GetPathRoot(path)).DriveType = DriveType.Fixed
        Catch ex As Exception
            Return False
        End Try
    End Function

    ''' <summary>Undo + no questions, but Windows still warns when a file is too big for the bin and would be lost.</summary>
    Public Sub Send(files As IReadOnlyList(Of String))
        Dim t As New Thread(Sub()
                                For i = 0 To files.Count - 1 Step 200
                                    Dim from = Marshal.StringToHGlobalUni(String.Join(ControlChars.NullChar, files.Skip(i).Take(200)) & ControlChars.NullChar & ControlChars.NullChar)
                                    Try
                                        Dim op As New SHFILEOPSTRUCT With {.wFunc = 3, .pFrom = from, .fFlags = &H40 Or &H10 Or &H4 Or &H400 Or &H4000}
                                        SHFileOperationW(op)
                                    Finally
                                        Marshal.FreeHGlobal(from)
                                    End Try
                                Next
                            End Sub)
        t.SetApartmentState(ApartmentState.STA)
        t.Start()
        t.Join()
    End Sub
End Module
