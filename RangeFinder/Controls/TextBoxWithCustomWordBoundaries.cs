using RangeFinder.Domain.Utilities;

namespace RangeFinder.Controls;

internal enum MouseDragMode
{
    None,
    Character,
    Word
}

public class TextBoxWithCustomWordBoundaries : TextBox
{
    private MouseDragMode dragMode = MouseDragMode.None;
    private int startCharIndex = -1;
    private int endCharIndex = -1;

    // Windows message constants
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_LBUTTONDBLCLK = 0x0203;

    protected override void WndProc(ref Message m)
    {
        int currentCharIndex; // Temporarily holds the char index under the mouse in all the different situations.

        switch (m.Msg)
        {
            case WM_LBUTTONDOWN:
                // Capture starting position
                dragMode = MouseDragMode.Character;
                startCharIndex = GetCharIndexFromMouse(m);
                this.SelectionStart = startCharIndex;
                this.SelectionLength = 0;
                break;

            case WM_MOUSEMOVE:
                if (dragMode == MouseDragMode.Character)
                {
                    currentCharIndex = GetCharIndexFromMouse(m);
                    int length = currentCharIndex - startCharIndex;
                    if (length >= 0)
                    {
                        this.SelectionStart = startCharIndex;
                        this.SelectionLength = length;
                    }
                    else
                    {
                        this.SelectionStart = currentCharIndex;
                        this.SelectionLength = startCharIndex - currentCharIndex;
                    }
                }
                else if (dragMode == MouseDragMode.Word)
                {
                    currentCharIndex = GetCharIndexFromMouse(m);
                    var (dragExtensionStartPos, selectionLength) = CustomWordSelector.GetWordAtPosition(this.Text, currentCharIndex - 1);
                    if (dragExtensionStartPos < 0)
                    {
                        break;
                    }
                    if (dragExtensionStartPos < startCharIndex)
                    {
                        this.SelectionStart = dragExtensionStartPos;
                        this.SelectionLength = endCharIndex - dragExtensionStartPos;
                    }
                    else
                    {
                        var rhsCharIndex = dragExtensionStartPos + selectionLength;
                        this.SelectionStart = startCharIndex;
                        this.SelectionLength = rhsCharIndex - startCharIndex;
                    }
                }
                break;

            case WM_LBUTTONUP:
                dragMode = MouseDragMode.None;
                break;

            case WM_LBUTTONDBLCLK:
                dragMode = MouseDragMode.Word;
                currentCharIndex = GetCharIndexFromMouse(m);
                var (startPos, doubleClickSelectionlength) = CustomWordSelector.GetWordAtPosition(this.Text, currentCharIndex - 1);

                this.SelectionStart = startPos;
                this.SelectionLength = doubleClickSelectionlength;
                startCharIndex = startPos;
                endCharIndex = startCharIndex + doubleClickSelectionlength;
                return;
        }

        base.WndProc(ref m); // Let default processing happen
    }

    private int GetCharIndexFromMouse(Message m)
    {
        // Extract mouse coordinates from lParam
        int x = (short)(m.LParam.ToInt32() & 0xFFFF);
        int y = (short)((m.LParam.ToInt32() >> 16) & 0xFFFF);

        // Convert to client coordinates
        var point = new System.Drawing.Point(x, y);

        // Map to character index
        return this.GetCharIndexFromPosition(point);
    }
}