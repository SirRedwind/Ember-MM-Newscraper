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

Imports System.ComponentModel
Imports EmberAPI

Friend Class TVShowSaveOperation
    Implements IDisposable

    Private ReadOnly _worker As New BackgroundWorker With {.WorkerReportsProgress = True}
    Private ReadOnly _waitTimer As New Timer With {.Interval = 100}
    Private ReadOnly _save As Func(Of Action(Of Integer, Integer), Database.DBElement)
    Private ReadOnly _canStart As Func(Of Boolean)

    Friend Event ProgressChanged As ProgressChangedEventHandler
    Friend Event Completed As RunWorkerCompletedEventHandler

    Friend Sub New(save As Func(Of Action(Of Integer, Integer), Database.DBElement), canStart As Func(Of Boolean))
        _save = save
        _canStart = canStart
        AddHandler _waitTimer.Tick, AddressOf TryStart
        AddHandler _worker.DoWork, AddressOf SaveWork
        AddHandler _worker.ProgressChanged, Sub(sender, e) RaiseEvent ProgressChanged(Me, e)
        AddHandler _worker.RunWorkerCompleted, Sub(sender, e) RaiseEvent Completed(Me, e)
    End Sub

    Friend Sub Start()
        _waitTimer.Start()
        TryStart(Me, EventArgs.Empty)
    End Sub

    Private Sub TryStart(sender As Object, e As EventArgs)
        If Not _canStart() Then Return
        _waitTimer.Stop()
        _worker.RunWorkerAsync()
    End Sub

    Private Sub SaveWork(sender As Object, e As DoWorkEventArgs)
        e.Result = _save(Sub(completed, total) _worker.ReportProgress(0, Tuple.Create(completed, total)))
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        _waitTimer.Dispose()
        _worker.Dispose()
    End Sub
End Class
