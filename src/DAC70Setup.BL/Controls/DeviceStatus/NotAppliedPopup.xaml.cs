using CommunityToolkit.Maui.Views;

namespace DAC70Setup.BL.Controls.DeviceStatus;

public partial class NotAppliedPopup : Popup
{
    public NotAppliedPopup(NotAppliedPopupViewModel viewModel)
    {
        InitializeComponent();

        BindingContext = viewModel;
    }
}
