//
//  ObservableObject.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Hayami;

/// <summary>値が変わったら画面に知らせる（Mac 版の @Observable に当たる）</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Notify(name);
        return true;
    }
}
