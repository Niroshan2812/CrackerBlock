using System.Windows;
using System.Windows.Input;
using AppBlocker.Core.Security;

namespace AppBlocker.UI.Views
{
    public partial class PinPromptDialog : Window
    {
        private readonly IPinSecurityService _pinService;
        public string VerifiedPin { get; private set; } = string.Empty;

        public PinPromptDialog(IPinSecurityService pinService, string promptText)
        {
            InitializeComponent();
            _pinService = pinService;
            TxtPrompt.Text = promptText;
            Loaded += (s, e) => PbPin.Focus();
        }

        private async void ConfirmButton_Click(object sender, RoutedEventArgs e)
        {
            await ValidateAndSubmitAsync();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private async void PbPin_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                await ValidateAndSubmitAsync();
            }
            else if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
            }
        }

        private async System.Threading.Tasks.Task ValidateAndSubmitAsync()
        {
            var pin = PbPin.Password?.Trim();
            if (string.IsNullOrEmpty(pin))
            {
                TxtError.Text = "Please enter your PIN.";
                TxtError.Visibility = Visibility.Visible;
                return;
            }

            if (_pinService.IsLockedOut(out var lockoutRem))
            {
                TxtError.Text = $"Too many failed attempts. Try again in {System.Math.Ceiling(lockoutRem.TotalSeconds)}s.";
                TxtError.Visibility = Visibility.Visible;
                PbPin.Password = string.Empty;
                return;
            }

            TxtError.Visibility = Visibility.Collapsed;
            var isValid = await _pinService.ValidateMasterPinAsync(pin);
            if (isValid)
            {
                VerifiedPin = pin;
                DialogResult = true;
                Close();
            }
            else
            {
                TxtError.Text = _pinService.IsLockedOut(out var triggeredRem)
                    ? $"Locked out for {System.Math.Ceiling(triggeredRem.TotalSeconds)}s due to failed attempts."
                    : "Incorrect PIN. Authorization denied.";
                TxtError.Visibility = Visibility.Visible;
                PbPin.Password = string.Empty;
                PbPin.Focus();
            }
        }
    }
}
