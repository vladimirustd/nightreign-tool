using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using NightreignTool.Interfaces;
using NightreignTool.Utilities;

namespace NightreignTool.ViewModels
{
    public abstract class BaseViewModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        protected virtual bool AreToggleWritesReady => true;

        // switched off while nothing could be written: the game still has these on
        private readonly HashSet<string> _owed = [];
        private string _settling;

        /// <summary>The tool leaves the game: what is owed is written even between two maps.</summary>
        protected bool IsLeaving { get; private set; }

        /// <summary>Tells the game what was switched off while no map was there.</summary>
        protected void SwitchOffWhatIsOwed()
        {
            foreach (var name in _owed.ToList())
            {
                _settling = name;
                try
                {
                    GetType().GetProperty(name)!.SetValue(this, false);
                }
                finally
                {
                    _settling = null;
                }
            }

            _owed.Clear();
        }

        /// <summary>Another game knows nothing of it.</summary>
        protected void ForgetWhatIsOwed() => _owed.Clear();

        /// <summary>Before the tool leaves the game, after everything has been switched off.</summary>
        public void Leave()
        {
            IsLeaving = true;
            SwitchOffWhatIsOwed();
            IsLeaving = false;
        }

        protected bool TrySetGuardedProperty(
            ref bool field,
            bool value,
            IMultiplayerGuardService guard,
            bool manual = true,
            [CallerMemberName] string propertyName = null)
        {
            if (propertyName == _settling) return true; // it is off already, only the game does not know
            if (value && AreToggleWritesReady && !(manual ? guard.TryToEnableCheats() : guard.CanEnableCheats))
            {
                if (manual)
                {
                    System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        OnPropertyChanged(propertyName);
                    }));
                }

                return false;
            }

            if (!SetProperty(ref field, value, propertyName)) return false;
            if (value || AreToggleWritesReady) _owed.Remove(propertyName);
            else _owed.Add(propertyName);
            return true;
        }
    }
}