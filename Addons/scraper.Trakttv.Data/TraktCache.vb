Friend NotInheritable Class TraktCache(Of TKey, TValue)

    Private ReadOnly _entries As New Dictionary(Of TKey, (Value As TValue, Expires As DateTime))
    Private ReadOnly _capacity As Integer
    Private ReadOnly _lifetime As TimeSpan

    Friend Sub New(capacity As Integer, lifetime As TimeSpan)
        _capacity = capacity
        _lifetime = lifetime
    End Sub

    Friend Function TryGet(key As TKey, ByRef value As TValue) As Boolean
        SyncLock _entries
            Dim entry As (Value As TValue, Expires As DateTime)
            If _entries.TryGetValue(key, entry) Then
                If entry.Expires > DateTime.UtcNow Then
                    value = entry.Value
                    Return True
                End If
                _entries.Remove(key)
            End If
        End SyncLock
        value = Nothing
        Return False
    End Function

    Friend Sub Store(key As TKey, value As TValue)
        If _lifetime <= TimeSpan.Zero Then Return
        SyncLock _entries
            Dim now = DateTime.UtcNow
            For Each expired In _entries.Where(Function(entry) entry.Value.Expires <= now).Select(Function(entry) entry.Key).ToArray()
                _entries.Remove(expired)
            Next
            If _entries.Count >= _capacity AndAlso Not _entries.ContainsKey(key) Then
                _entries.Remove(_entries.OrderBy(Function(entry) entry.Value.Expires).First().Key)
            End If
            _entries(key) = (value, now.Add(_lifetime))
        End SyncLock
    End Sub

    Friend Sub Clear()
        SyncLock _entries
            _entries.Clear()
        End SyncLock
    End Sub

End Class
