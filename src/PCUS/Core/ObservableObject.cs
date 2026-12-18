using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Pcus.Core;

/// <summary>Small base class for INotifyPropertyChanged.</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>Sets and notifies only if the value really changed. Unchanged values don't redraw the UI.</summary>
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}

public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;

    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => _execute(parameter);
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>Fixed-capacity history buffer (for charts).</summary>
public sealed class History
{
    private readonly double[] _buffer;
    private int _start;
    private int _count;

    public History(int capacity) => _buffer = new double[capacity];

    public int Capacity => _buffer.Length;

    public void Add(double? value)
    {
        // Moments with no data are stored as NaN; the chart skips those points (no made-up values).
        var v = value ?? double.NaN;
        if (_count < _buffer.Length)
        {
            _buffer[(_start + _count) % _buffer.Length] = v;
            _count++;
        }
        else
        {
            _buffer[_start] = v;
            _start = (_start + 1) % _buffer.Length;
        }
    }

    /// <summary>Returns a new array in chronological order (for UI binding).</summary>
    public double[] ToArray()
    {
        var result = new double[_count];
        for (int i = 0; i < _count; i++) result[i] = _buffer[(_start + i) % _buffer.Length];
        return result;
    }
}
