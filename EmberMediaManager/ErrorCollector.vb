' ################################################################################
' #                             EMBER MEDIA MANAGER                              #
' ################################################################################
' ################################################################################
' # This file is part of Ember Media Manager.                                    #
' #                                                                              #
' # Ember Media Manager is free software: you can redistribute it and/or modify  #
' # it under the terms of the GNU General Public License as published by         #
' # the Free Software Foundation, either version 3 of the License, or            #
' # (at your option) any later version.                                          #
' #                                                                              #
' # Ember Media Manager is distributed in the hope that it will be useful,       #
' # but WITHOUT ANY WARRANTY; without even the implied warranty of               #
' # MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the                #
' # GNU General Public License for more details.                                 #
' #                                                                              #
' # You should have received a copy of the GNU General Public License            #
' # along with Ember Media Manager.  If not, see <http://www.gnu.org/licenses/>. #
' ################################################################################

Imports EmberAPI
Imports NLog

''' <summary>
''' Keeps the errors of this session, so the main window can show them. Many of them come from background work that has no window of its own.
''' </summary>
Public NotInheritable Class ErrorCollector

    Public Structure Entry
        Public Time As Date
        Public Message As String
        Public Details As String
    End Structure

    Private NotInheritable Class ErrorTarget
        Inherits NLog.Targets.Target

        Protected Overrides Sub Write(ByVal logEvent As LogEventInfo)
            Add(logEvent)
        End Sub
    End Class

    Private Const Limit As Integer = 500
    Private Shared ReadOnly _entries As New List(Of Entry)
    Private Shared _saveErrors As Integer

    ''' <summary>
    ''' Number of NFO and image files that could not be saved since Ember started. The save functions only log it.
    ''' </summary>
    Public Shared ReadOnly Property SaveErrors As Integer
        Get
            Return Threading.Volatile.Read(_saveErrors)
        End Get
    End Property

    ''' <summary>
    ''' Raised on the thread that reported the error
    ''' </summary>
    Public Shared Event Changed()

    Public Shared Sub Start()
        If LogManager.Configuration Is Nothing Then LogManager.Configuration = New Config.LoggingConfiguration
        If LogManager.Configuration.FindTargetByName("Session") IsNot Nothing Then Return
        Dim target As New ErrorTarget With {.Name = "Session"}
        LogManager.Configuration.AddTarget(target)
        LogManager.Configuration.LoggingRules.Add(New Config.LoggingRule("*", LogLevel.Error, target))
        LogManager.ReconfigExistingLoggers()
    End Sub

    Private Shared Sub Add(ByVal logEvent As LogEventInfo)
        Dim message = logEvent.FormattedMessage
        If logEvent.LoggerName.StartsWith("EmberAPI.") AndAlso message.StartsWith("Save") Then Threading.Interlocked.Increment(_saveErrors)
        If logEvent.Exception IsNot Nothing Then
            Dim cause = logEvent.Exception
            While TypeOf cause Is AggregateException AndAlso cause.InnerException IsNot Nothing
                cause = cause.InnerException
            End While
            'most messages are only the name of the method
            message = If(message.Contains(" "), String.Concat(message.Trim, " | ", cause.Message), cause.Message)
        End If
        message = System.Text.RegularExpressions.Regex.Replace(message, "\s+", " ").Trim
        SyncLock _entries
            If _entries.Count >= Limit Then _entries.RemoveAt(0)
            _entries.Add(New Entry With {.Time = logEvent.TimeStamp, .Message = message,
                .Details = String.Concat(logEvent.LoggerName, Environment.NewLine, logEvent.FormattedMessage, Environment.NewLine, logEvent.Exception)})
        End SyncLock
        RaiseEvent Changed()
    End Sub

    Public Shared Function GetAll() As List(Of Entry)
        SyncLock _entries
            Return New List(Of Entry)(_entries)
        End SyncLock
    End Function

    Public Shared Sub Clear()
        SyncLock _entries
            _entries.Clear()
        End SyncLock
        RaiseEvent Changed()
    End Sub

End Class
