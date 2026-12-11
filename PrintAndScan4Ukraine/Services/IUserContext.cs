using PrintAndScan4Ukraine.Model;
using System;

namespace PrintAndScan4Ukraine.Services
{
    /// <summary>
    /// Holds the signed-in user for the lifetime of the application. Replaces
    /// the static <c>MainViewModel.GetUser()</c> accessor used to pass the user
    /// between windows.
    /// </summary>
    public interface IUserContext
    {
        Users Current { get; }

        event EventHandler? Changed;

        void Set(Users user);
    }

    public sealed class UserContext : IUserContext
    {
        private Users _current = new() { Access = Access.None };

        public Users Current => _current;

        public event EventHandler? Changed;

        public void Set(Users user)
        {
            _current = user ?? new Users { Access = Access.None };
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
