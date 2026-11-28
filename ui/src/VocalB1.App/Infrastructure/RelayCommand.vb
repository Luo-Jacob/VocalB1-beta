Imports System.Windows.Input

Namespace Infrastructure

    Public NotInheritable Class RelayCommand
        Implements ICommand

        Private ReadOnly _execute As Action(Of Object)
        Private ReadOnly _canExecute As Func(Of Object, Boolean)

        Public Sub New(execute As Action(Of Object), Optional canExecute As Func(Of Object, Boolean) = Nothing)
            _execute = execute
            _canExecute = canExecute
        End Sub

        Public Event CanExecuteChanged As EventHandler Implements ICommand.CanExecuteChanged

        Public Function CanExecute(parameter As Object) As Boolean Implements ICommand.CanExecute
            Return If(_canExecute Is Nothing, True, _canExecute(parameter))
        End Function

        Public Sub Execute(parameter As Object) Implements ICommand.Execute
            _execute(parameter)
        End Sub

        Public Sub RaiseCanExecuteChanged()
            RaiseEvent CanExecuteChanged(Me, EventArgs.Empty)
        End Sub
    End Class

    ''' <summary>Asynchronous command: disabled while executing; exceptions fall back to the unified error handler.</summary>
    Public NotInheritable Class AsyncRelayCommand
        Implements ICommand

        Private ReadOnly _execute As Func(Of Object, Task)
        Private ReadOnly _canExecute As Func(Of Object, Boolean)
        Private ReadOnly _onError As Action(Of Exception)
        Private _running As Boolean

        Public Sub New(
            execute As Func(Of Object, Task),
            Optional canExecute As Func(Of Object, Boolean) = Nothing,
            Optional onError As Action(Of Exception) = Nothing)
            _execute = execute
            _canExecute = canExecute
            _onError = onError
        End Sub

        Public Event CanExecuteChanged As EventHandler Implements ICommand.CanExecuteChanged

        Public Function CanExecute(parameter As Object) As Boolean Implements ICommand.CanExecute
            Return Not _running AndAlso If(_canExecute Is Nothing, True, _canExecute(parameter))
        End Function

        Public Async Sub Execute(parameter As Object) Implements ICommand.Execute
            If Not CanExecute(parameter) Then
                Return
            End If

            _running = True
            RaiseCanExecuteChanged()
            Try
                Await _execute(parameter)
            Catch ex As Exception
                _onError?.Invoke(ex)
            Finally
                _running = False
                RaiseCanExecuteChanged()
            End Try
        End Sub

        Public Sub RaiseCanExecuteChanged()
            RaiseEvent CanExecuteChanged(Me, EventArgs.Empty)
        End Sub
    End Class

End Namespace
