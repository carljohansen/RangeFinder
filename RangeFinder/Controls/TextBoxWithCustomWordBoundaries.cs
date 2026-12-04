using RangeFinder.Domain.Utilities;

namespace RangeFinder.Controls;

public class TextBoxWithCustomWordBoundaries : TextBox
{
    protected override void WndProc(ref System.Windows.Forms.Message m)
    {
        if (m.Msg == 0x0203) // WM_LBUTTONDBLCLK
        {
            int start = this.SelectionStart;
            if (start < 1) start = 1;
            var (startPos, length) = CustomWordSelector.GetWordAtPosition(this.Text, start - 1);

            this.SelectionStart = startPos;
            this.SelectionLength = length;
            return;

            // TODO: a side effect of this is that a subsequent mouse drag will not alter the selection at all.
        }

        base.WndProc(ref m);
    }
}