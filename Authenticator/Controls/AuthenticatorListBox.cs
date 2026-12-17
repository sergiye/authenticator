using sergiye.Common;
using System;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Authenticator {
  internal class AuthenticatorListBox : ListBox {

    public class ListItem {

      public ListItem(AuthAuthenticator auth, int index) {
        Authenticator = auth;
        LastUpdate = DateTime.MinValue;
        Index = index;
        DisplayUntil = DateTime.MinValue;
      }

      public int Index { get; set; }
      public AuthAuthenticator Authenticator { get; set; }
      public DateTime LastUpdate { get; set; }
      public DateTime DisplayUntil { get; set; }
      public string LastCode { get; set; }
      public bool Dragging { get; set; }
      public int UnprotectCount { get; set; }
      public int AutoWidth { get; set; }
    }

    private const int MARGIN_LEFT = 4;
    private const int MARGIN_RIGHT = 4;
    private const int ICON_MARGIN_RIGHT = 8;
    private const int PIE_STARTANGLE = 270;
    private const int PIE_SWEEPANGLE = 360;
    private const string NO_CODE_TEXT = "- - - - - -";

    private int marginTop = 1;
    private int iconSize = 40;
    private int pieSize = 36;
    private int pieMarginTop = 2;
    private int progressSize = 4;
    private int labelMarginTop = 1;
    private Font labelFont = new Font("Microsoft Sans Serif", 10F, FontStyle.Regular, GraphicsUnit.Point, 0);
    private Font pieFont = new Font("Microsoft Sans Serif", 7F, FontStyle.Regular, GraphicsUnit.Point, 0);

    public event EventHandler<ListItem> ItemRemoved;

    public event EventHandler Reordered;

    [Category("Action")]
    public event ScrollEventHandler Scrolled;

    public new event EventHandler<AuthAuthenticator> DoubleClick;

    private Brush backColorBrush;
    private Brush foreColorBrush;
    private Brush codeBrush;
    private Brush selectedCodeBrush;
    private Brush selectedBackBrush;
    private Brush selectedForeBrush;
    private Pen linePen;

    private TextBox renameTextbox;
    private ListItem currentItem;
    private Point mouseDownLocation = Point.Empty;
    // private Point mouseMoveLocation = Point.Empty;
    private Bitmap draggedBitmap;
    private ListItem draggedItem;
    private Rectangle draggedBitmapRect;
    private int draggedBitmapOffsetY;
    private DateTime lastDragScroll;

    public AuthenticatorListBox() {
      // set owner draw styling
      SetStyle(
        ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw |
        ControlStyles.UserPaint, true);
      DrawMode = DrawMode.OwnerDrawFixed;
      ReadOnly = true;
      AllowDrop = true;
      DoubleBuffered = true;

      // hook the scroll event
      Scrolled += AuthenticatorListBox_Scrolled;

      // hook the context menu
      ContextMenuStrip = new ContextMenuStrip();
      ContextMenuStrip.Opening += ContextMenuStrip_Opening;

      ApplyColors();

      // preload the content menu
      LoadContextMenuStrip();
    }

    public override int ItemHeight {
      get => base.ItemHeight;
      set {
        if (base.ItemHeight == value)
          return;
        base.ItemHeight = value;
        iconSize = ItemHeight * 2 / 3;
        pieSize = ItemHeight * 3 / 5;
        progressSize = ItemHeight / 20;

        marginTop = (ItemHeight - iconSize) / 2;
        labelMarginTop = marginTop / 4;
        pieMarginTop = (ItemHeight - pieSize) / 2;
      }
    }

    public override Font Font {
      get => base.Font;
      set {
        if (Equals(base.Font, value))
          return;
        base.Font = value;
        labelFont?.Dispose();
        labelFont = new Font("Microsoft Sans Serif", Font.Size * 2 / 3, FontStyle.Regular, GraphicsUnit.Point, 0);
        pieFont?.Dispose();
        pieFont = new Font("Microsoft Sans Serif", Font.Size / 2, FontStyle.Regular, GraphicsUnit.Point, 0);
      }
    }

    protected override void OnMouseWheel(MouseEventArgs e) {
      base.OnMouseWheel(e);

      var y = e.Delta * ItemHeight + marginTop;
      var args = new ScrollEventArgs(ScrollEventType.ThumbPosition, y, ScrollOrientation.VerticalScroll);
      Scrolled?.Invoke(this, args);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e) {
      var item = CurrentItem;
      if (item != null) {
        DoubleClick?.Invoke(this, item.Authenticator);
      }
    }

    #region Control Events

    protected override void OnResize(EventArgs e) {
      base.OnResize(e);
      SetRenameTextboxLocation();
    }

    private void AuthenticatorListBox_Scrolled(object sender, ScrollEventArgs e) {
      if (e.Type == ScrollEventType.EndScroll || e.Type == ScrollEventType.ThumbPosition) {
        SetRenameTextboxLocation();
      }
    }

    private void ContextMenu_Click(object sender, EventArgs e) {
      ProcessMenu((ToolStripItem)sender);
    }

    private void ContextMenuStrip_Opening(object sender, CancelEventArgs e) {
      SetContextMenuItems();
    }

    public void Tick(object sender, EventArgs e) {
      for (var index = 0; index < Items.Count; index++) {
        // get the item
        if (!(Items[index] is ListItem item)) continue;
        var auth = item.Authenticator;

        var y = ItemHeight * index - TopIndex * ItemHeight;
        if (auth.AutoRefresh) {
          // for auto refresh we repaint the pie or the code too
          Invalidate(new Rectangle(0, y, Width, ItemHeight), false);
          item.LastUpdate = DateTime.Now;
        }
        else {
          // check if we need to redraw
          if (item.DisplayUntil != DateTime.MinValue) {
            // clear the item
            if (item.DisplayUntil <= DateTime.Now) {
              item.DisplayUntil = DateTime.MinValue;
              item.LastUpdate = DateTime.MinValue;
              item.LastCode = null;

              if (item.Authenticator.AuthenticatorData != null && item.Authenticator.AuthenticatorData.PasswordType ==
                  Authenticator.PasswordTypes.Explicit) {
                ProtectAuthenticator(item);
              }

              SetCursor(PointToClient(MousePosition));
            }

            Invalidate(new Rectangle(0, y, Width, ItemHeight), false);
          }
        }
      }
    }

    protected override void OnMouseDown(MouseEventArgs e) {
      // set the current item based on position
      SetCurrentItem(e.Location);
      mouseDownLocation = e.Location;

      base.OnMouseDown(e);
    }

    private Rectangle GetCodeRectangle(string authenticatorName, int top) {
      using (var g = CreateGraphics()) {
        var labelSize = g.MeasureString(authenticatorName, labelFont);
        var codeSize = g.MeasureString(NO_CODE_TEXT, Font);
        var codeVertShift = (int) (labelSize.Height + (ItemHeight - labelSize.Height - codeSize.Height) / 2);
        return new Rectangle(MARGIN_LEFT + iconSize + ICON_MARGIN_RIGHT,
          top + codeVertShift, (int) codeSize.Width, (int) codeSize.Height);
      }
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);

      if ((e.Button & MouseButtons.Left) != 0) {
        // if this was in a refresh icon, we do a refresh
        var index = IndexFromPoint(e.Location);
        if (index >= 0 && index < Items.Count) {
          if (!(Items[index] is ListItem item)) return;
          var y = ItemHeight * index - ItemHeight * TopIndex;
          var hasVScroll = Height < Items.Count * ItemHeight;
          if (!item.Authenticator.AutoRefresh && item.DisplayUntil < DateTime.Now
                                              && GetCodeRectangle(item.Authenticator.Name, y).Contains(e.Location) ||
                                                new Rectangle(
                                                Width - (pieSize + MARGIN_RIGHT) -
                                                (hasVScroll ? SystemInformation.VerticalScrollBarWidth : 0),
                                                y + marginTop, pieSize, pieSize).Contains(e.Location)) {
            if (UnprotectAuthenticator(item) == DialogResult.Cancel) {
              return;
            }

            // reduce unprotect count if already displayed
            if (item.DisplayUntil != DateTime.MinValue && item.UnprotectCount > 1) {
              ProtectAuthenticator(item);
            }

            item.LastCode = item.Authenticator.CurrentCode;
            item.LastUpdate = DateTime.Now;
            item.DisplayUntil = DateTime.Now.AddSeconds(10);

            if (item.Authenticator.CopyOnCode) {
              // copy to clipboard
              item.Authenticator.CopyCodeToClipboard(Parent as Form, item.LastCode);
            }

            RefreshCurrentItem();
          }
        }
      }

      // dispose and reset the dragging
      mouseDownLocation = Point.Empty;
      if (draggedBitmap != null) {
        draggedBitmap.Dispose();
        draggedBitmap = null;
        Invalidate(draggedBitmapRect);
      }

      draggedItem = null;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      // mouseMoveLocation = e.Location;

      // if we are moving with LeftMouse down and moved more than 2 pixels then we are dragging
      if (e.Button == MouseButtons.Left && mouseDownLocation != Point.Empty && Items.Count > 1) {
        var dx = Math.Abs(mouseDownLocation.X - e.Location.X);
        var dy = Math.Abs(mouseDownLocation.Y - e.Location.Y);
        if (dx > 2 || dy > 2) {
          draggedItem = CurrentItem;

          // get a snapshot of the current item for the drag
          var hasVScroll = Height < Items.Count * ItemHeight;
          draggedBitmap = new Bitmap(Width - (hasVScroll ? SystemInformation.VerticalScrollBarWidth : 0), ItemHeight);
          draggedBitmapRect = Rectangle.Empty;
          using (var g = Graphics.FromImage(draggedBitmap)) {
            var y = ItemHeight * CurrentItem.Index - ItemHeight * TopIndex;

            var screen = Parent.PointToScreen(new Point(Location.X, Location.Y + y));
            g.CopyFromScreen(screen.X, screen.Y, 0, 0,
              new Size(Width - (hasVScroll ? SystemInformation.VerticalScrollBarWidth : 0), ItemHeight),
              CopyPixelOperation.SourceCopy);

            // save offset in Y from top of item
            draggedBitmapOffsetY = e.Y - y;
          }

          // make the bitmap darker
          Lighten(draggedBitmap, -10);

          draggedItem.Dragging = true;
          RefreshItem(draggedItem);

          // moved enough so start drag
          var dragged = draggedItem;
          var startIndex = dragged.Index;
          var result = DragDropEffects.None;
          try {
            result = DoDragDrop(dragged, DragDropEffects.Move);
          }
          finally {
            EndDrag(dragged, startIndex, result != DragDropEffects.None);
          }
        }
      }
      else if (e.Button == MouseButtons.None) {
        SetCursor(e.Location);
      }

      base.OnMouseMove(e);
    }

    protected override void OnDragOver(DragEventArgs e) {
      var screen = Parent.RectangleToScreen(new Rectangle(Location.X, Location.Y, Width, Height));
      var mousePoint = new Point(e.X, e.Y);
      if (!screen.Contains(mousePoint)) {
        e.Effect = DragDropEffects.None;
      }
      else if (draggedBitmap != null) {
        e.Effect = DragDropEffects.Move;
        var mouseClientPoint = PointToClient(mousePoint);
        MoveDraggedItemTo(mouseClientPoint);

        // the dragged image is drawn in OnPaint, so only the old and the new areas are invalidated
        var y = Math.Max(mouseClientPoint.Y - draggedBitmapOffsetY, 0);
        var rect = new Rectangle(0, y, draggedBitmap.Width, draggedBitmap.Height);
        Invalidate(draggedBitmapRect == Rectangle.Empty ? rect : Rectangle.Union(rect, draggedBitmapRect), false);
        draggedBitmapRect = rect;
        Update();
      }
    }

    protected override void OnQueryContinueDrag(QueryContinueDragEventArgs e) {
      var screen = Parent.RectangleToScreen(new Rectangle(Location.X, Location.Y, Width, Height));
      var mousePoint = Cursor.Position;

      // if ESC is pressed, always stop
      if (e.EscapePressed || ((e.KeyState & 1) == 0 && !screen.Contains(mousePoint))) {
        // state is restored in EndDrag after DoDragDrop returns
        e.Action = DragAction.Cancel;
      }
      else {
        var now = DateTime.Now;

        // if we are at the top or bottom, scroll every 150ms
        if (mousePoint.Y >= screen.Bottom) {
          var visible = ClientSize.Height / ItemHeight;
          var maxTopIndex = Math.Max(Items.Count - visible + 1, 0);
          if (TopIndex < maxTopIndex && now.Subtract(lastDragScroll).TotalMilliseconds >= 150) {
            TopIndex++;
            lastDragScroll = now;
            Refresh();
          }
        }
        else if (mousePoint.Y <= screen.Top) {
          // var visible = ClientSize.Height / ItemHeight;
          if (TopIndex > 0 && now.Subtract(lastDragScroll).TotalMilliseconds >= 150) {
            TopIndex--;
            lastDragScroll = now;
            Refresh();
          }
        }

        base.OnQueryContinueDrag(e);
      }
    }

    // moves the dragged item to the row under the mouse right away, so other rows shift during the drag
    private void MoveDraggedItemTo(Point clientPoint) {
      var item = draggedItem;
      if (item == null) return;

      var index = IndexFromPoint(clientPoint);
      if (index < 0) {
        index = clientPoint.Y < 0 ? 0 : Items.Count - 1;
      }

      if (index == item.Index) return;
      MoveItem(item, index);
    }

    private void MoveItem(ListItem item, int index) {
      var topIndex = TopIndex;
      var oldIndex = item.Index;
      // stop painting as we reorder to reduce flicker
      WinApiHelper.SendMessage(Handle, WinApiHelper.WM_SETREDRAW, 0, IntPtr.Zero);
      try {
        Items.Remove(item);
        Items.Insert(index, item);

        // set the correct indexes of our items
        for (var i = 0; i < Items.Count; i++) {
          ((ListItem) Items[i]).Index = i;
        }

        TopIndex = topIndex;
      }
      finally {
        // resume painting
        WinApiHelper.SendMessage(Handle, WinApiHelper.WM_SETREDRAW, 1, IntPtr.Zero);
      }

      // only the rows between the old and the new position changed
      var top = (Math.Min(oldIndex, index) - TopIndex) * ItemHeight;
      var bottom = (Math.Max(oldIndex, index) + 1 - TopIndex) * ItemHeight;
      Invalidate(new Rectangle(0, top, Width, bottom - top), false);
    }

    private void EndDrag(ListItem item, int startIndex, bool dropped) {
      // dragging was cancelled, return the item to its original place
      if (!dropped && item.Index != startIndex) {
        MoveItem(item, startIndex);
      }

      item.Dragging = false;
      draggedItem = null;
      mouseDownLocation = Point.Empty;
      if (draggedBitmap != null) {
        draggedBitmap.Dispose();
        draggedBitmap = null;
      }

      draggedBitmapRect = Rectangle.Empty;
      Invalidate();

      if (dropped && item.Index != startIndex) {
        Reordered?.Invoke(this, EventArgs.Empty);
      }
    }

    protected override void WndProc(ref Message msg) {
      if (msg.Msg == WinApiHelper.WM_VSCROLL) {
        if (Scrolled != null) {
          var si = new WinApiHelper.ScrollInfoStruct();
          si.FMask = WinApiHelper.SIF_ALL;
          si.CbSize = Marshal.SizeOf(si);
          WinApiHelper.GetScrollInfo(msg.HWnd, 0, ref si);

          if (msg.WParam.ToInt32() == WinApiHelper.SB_ENDSCROLL) {
            Scrolled?.Invoke(this, new ScrollEventArgs(ScrollEventType.EndScroll, si.NPos));
          }
          else if (msg.WParam.ToInt32() == WinApiHelper.SB_THUMBTRACK) {
            Scrolled?.Invoke(this, new ScrollEventArgs(ScrollEventType.ThumbTrack, si.NPos));
          }
        }
      }

      base.WndProc(ref msg);
    }

    #endregion

    #region Item renaming

    private void SetRenameTextboxLocation() {
      if (renameTextbox == null || !renameTextbox.Visible) return;
      if (renameTextbox.Tag is not ListItem item) return;
      var y = ItemHeight * item.Index - TopIndex * ItemHeight + labelMarginTop;
      if (RenameTextbox.Location.Y != y) {
        RenameTextbox.Location = RenameTextbox.Location with {Y = y};
      }
      Refresh();
    }

    public TextBox RenameTextbox {
      get {
        var hasVScroll = Height < Items.Count * ItemHeight;
        var labelMaxWidth = GetMaxAvailableLabelWidth(Width - Margin.Horizontal - DefaultPadding.Horizontal -
                                                      (hasVScroll ? SystemInformation.VerticalScrollBarWidth : 0));
        if (renameTextbox == null) {
          renameTextbox = new TextBox();
          renameTextbox.Name = "renameTextBox";
          renameTextbox.AllowDrop = true;
          renameTextbox.CausesValidation = false;
          renameTextbox.Font = labelFont;
          renameTextbox.Location = new Point(0, 0);
          renameTextbox.Multiline = false;
          renameTextbox.Name = "secretCodeField";
          renameTextbox.Size = new Size(labelMaxWidth, 22);
          renameTextbox.TabIndex = 0;
          renameTextbox.Visible = false;
          renameTextbox.Leave += RenameTextbox_Leave;
          renameTextbox.KeyPress += RenameTextbox_KeyPress;

          Controls.Add(renameTextbox);
        }
        else {
          renameTextbox.Width = labelMaxWidth;
          renameTextbox.Font = labelFont;
        }

        return renameTextbox;
      }
    }

    public bool IsRenaming => RenameTextbox.Visible;

    public void EndRenaming(bool save = true) {
      if (!save) {
        RenameTextbox.Tag = null;
      }
      RenameTextbox.Visible = false;
    }

    private void RenameTextbox_KeyPress(object sender, KeyPressEventArgs e) {
      if (e.KeyChar == 27) {
        RenameTextbox.Tag = null;
        RenameTextbox.Visible = false;
        e.Handled = true;
      }
      else if (e.KeyChar == 13 || e.KeyChar == 9) {
        RenameTextbox.Visible = false;
        e.Handled = true;
      }
    }

    private void RenameTextbox_Leave(object sender, EventArgs e) {
      RenameTextbox.Visible = false;
      if (RenameTextbox.Tag is not ListItem item) return;
      var newname = RenameTextbox.Text.Trim();
      if (newname.Length == 0) return;
      // force the auto width to be recalculated when we set the name
      item.AutoWidth = 0;
      item.Authenticator.Name = newname;
      RefreshItem(item.Index);
    }

    #endregion

    #region Public Properties

    public bool ReadOnly { get; set; }

    public ListItem CurrentItem {
      get {
        if (currentItem == null && Items.Count != 0) {
          currentItem = (ListItem)Items[0];
        }
        return currentItem;
      }
      set {
        currentItem = value;
        SelectedItem = value;
      }
    }

    #endregion

    #region Private methods

    private void SetCurrentItem(Point mouseLocation) {
      var index = IndexFromPoint(mouseLocation);
      if (index < 0) {
        index = 0;
      }
      else if (index >= Items.Count) {
        index = Items.Count - 1;
      }

      if (index >= Items.Count) {
        CurrentItem = null;
      }
      else {
        CurrentItem = Items[index] as ListItem;
      }
    }

    private void SetCursor(Point mouseLocation, Cursor force = null) {
      // set cursor if we are over a refresh icon OR over the code area
      var cursor = Cursor.Current;
      if (force == null) {
        var index = IndexFromPoint(mouseLocation);
        if (index >= 0 && index < Items.Count) {
          if (!(Items[index] is ListItem item)) return;
          var y = ItemHeight * index - TopIndex * ItemHeight;
          var hasVScroll = Height < Items.Count * ItemHeight;
          if (!item.Authenticator.AutoRefresh && item.DisplayUntil < DateTime.Now
                                              && GetCodeRectangle(item.Authenticator.Name, y).Contains(mouseLocation) ||
                                                new Rectangle(
                                                  Width - (pieSize + MARGIN_RIGHT) -
                                                  (hasVScroll ? SystemInformation.VerticalScrollBarWidth : 0),
                                                  y + marginTop, pieSize, pieSize)
                                                .Contains(mouseLocation)) {
            cursor = Cursors.Hand;
          }
        }
      }
      else {
        cursor = force;
      }

      if (Cursor.Current != cursor) {
        Cursor.Current = cursor;
      }
    }

    private static DialogResult UnprotectAuthenticator(ListItem item, Screen screen = null) {
      return UnprotectAuthenticator(item, out _, screen);
    }

    // prompted tells whether the password was entered just now, as OK is also returned for an already unlocked item
    private static DialogResult UnprotectAuthenticator(ListItem item, out bool prompted, Screen screen = null) {
      prompted = false;
      // keep a count so we can have multiples
      if (item.UnprotectCount > 0) {
        item.UnprotectCount++;
        return DialogResult.OK;
      }

      // if there is no protection return None
      var auth = item.Authenticator;
      if (auth.AuthenticatorData == null || !auth.AuthenticatorData.RequiresPassword) {
        return DialogResult.None;
      }

      // request the password
      using var getPassForm = new UnprotectPasswordForm {
        Authenticator = auth
      };
      if (screen != null) {
        // center on the current windows screen (in case of multiple monitors)
        getPassForm.StartPosition = FormStartPosition.Manual;
        var left = screen.Bounds.Width / 2 - getPassForm.Width / 2 + screen.Bounds.Left;
        var top = screen.Bounds.Height / 2 - getPassForm.Height / 2 + screen.Bounds.Top;
        getPassForm.Location = new Point(left, top);
      }

      var result = getPassForm.ShowDialog();
      if (result == DialogResult.OK) {
        item.UnprotectCount++;
        prompted = true;
      }

      return result;
    }

    private bool ConfirmPassword(Func<string, bool> checkPassword) {
      var invalidPassword = false;
      while (true) {
        using (var checkForm = new GetPasswordForm { InvalidPassword = invalidPassword }) {
          if (checkForm.ShowDialog(this) == DialogResult.Cancel) {
            return false;
          }
          if (checkPassword(checkForm.Password)) {
            return true;
          }
        }
        invalidPassword = true;
      }
    }

    private static void ProtectAuthenticator(ListItem item) {
      // if already protected just decrement counter
      item.UnprotectCount--;
      if (item.UnprotectCount > 0) {
        return;
      }

      // re-protect the authenticator
      var auth = item.Authenticator;
      if (auth.AuthenticatorData == null) {
        return;
      }

      auth.AuthenticatorData.Protect();
      item.UnprotectCount = 0;
    }

    private void LoadContextMenuStrip() {
      ContextMenuStrip.Items.Clear();

      ContextMenuStrip.Items.Add(new ToolStripLabel {
        Name = "contextMenuItemName",
        ForeColor = ForeColor
      });

      AuthHelper.AddMenuItem(ContextMenuStrip.Items);
      AuthHelper.AddMenuItem(ContextMenuStrip.Items, "Show Code", "showCodeMenuItem", ContextMenu_Click, Keys.Control | Keys.Space);
      AuthHelper.AddMenuItem(ContextMenuStrip.Items, "Copy Code", "copyCodeMenuItem", ContextMenu_Click, Keys.Control| Keys.Shift| Keys.C);
      AuthHelper.AddMenuItem(ContextMenuStrip.Items, "Show Secret Key...", "showGoogleSecretMenuItem", ContextMenu_Click, Keys.Control | Keys.Shift | Keys.V);
      AuthHelper.AddMenuItem(ContextMenuStrip.Items);
      AuthHelper.AddMenuItem(ContextMenuStrip.Items, "Auto Refresh", "autoRefreshMenuItem", ContextMenu_Click, Keys.Control | Keys.Shift | Keys.A);
      AuthHelper.AddMenuItem(ContextMenuStrip.Items, "Copy on New Code", "copyOnCodeMenuItem", ContextMenu_Click);
      AuthHelper.AddMenuItem(ContextMenuStrip.Items);

      var menuItem = AuthHelper.AddMenuItem(ContextMenuStrip.Items, "Icon", "iconMenuItem");
      AuthHelper.AddMenuItem(menuItem.DropDownItems, "Auto", "iconMenuItem_default", ContextMenu_Click, tag: string.Empty);
      AuthHelper.AddMenuItem(menuItem.DropDownItems, "File...", "iconMenuItem_File", ContextMenu_Click);
      AuthHelper.AddMenuItem(menuItem.DropDownItems);
      var iconIndex = 1;
      var parentItem = menuItem;
      foreach (var entry in AuthHelper.AuthenticatorIcons) {
        var icon = entry.Key;
        var iconFile = entry.Value;
        if (iconFile.Length == 0) {
          parentItem.DropDownItems.Add(new ToolStripSeparator());
        }
        else if (icon.StartsWith("+")) {
          if (parentItem.Tag is ToolStripMenuItem parentMenu) {
            parentItem = parentMenu;
          }
          parentItem = AuthHelper.AddMenuItem(parentItem.DropDownItems, icon.Substring(1), null, ContextMenu_Click, Keys.None, parentItem, AuthHelper.GetIconBitmap(iconFile));
        }
        else {
          AuthHelper.AddMenuItem(parentItem.DropDownItems, icon, "iconMenuItem_" + iconIndex++, ContextMenu_Click, Keys.None, iconFile, AuthHelper.GetIconBitmap(iconFile));
        }
      }

      AuthHelper.AddMenuItem(ContextMenuStrip.Items, "Rename", "renameMenuItem", ContextMenu_Click, Keys.F2);
      AuthHelper.AddMenuItem(ContextMenuStrip.Items, "Set Password...", "setPasswordMenuItem", ContextMenu_Click, Keys.Control | Keys.P);
      AuthHelper.AddMenuItem(ContextMenuStrip.Items, "Delete", "deleteMenuItem", ContextMenu_Click);
    }

    private void SetContextMenuItems() {
      var menu = ContextMenuStrip;
      var item = CurrentItem;
      AuthAuthenticator auth;
      if (item == null || (auth = item.Authenticator) == null || auth.AuthenticatorData == null)
        return;

      if (menu.Items.Cast<ToolStripItem>().FirstOrDefault(i => i.Name == "contextMenuItemName") is ToolStripLabel labelItem) {
        labelItem.Text = item.Authenticator.Name;
        labelItem.Image = item.Authenticator.Icon;
      }

      if (menu.Items.Cast<ToolStripItem>().FirstOrDefault(i => i.Name == "setPasswordMenuItem") is ToolStripMenuItem menuItem)
        menuItem.Text = item.Authenticator.AuthenticatorData.PasswordType == Authenticator.PasswordTypes.Explicit
          ? "Change or Remove Password..."
          : "Set Password...";

      menuItem = menu.Items.Cast<ToolStripItem>().FirstOrDefault(i => i.Name == "showCodeMenuItem") as ToolStripMenuItem;
      if (menuItem != null) menuItem.Visible = !auth.AutoRefresh;
      //
      menuItem = menu.Items.Cast<ToolStripItem>().FirstOrDefault(i => i.Name == "showGoogleSecretMenuItem") as ToolStripMenuItem;
      if (menuItem != null)
        menuItem.Visible = auth.AuthenticatorData is GoogleAuthenticator || auth.AuthenticatorData is HotpAuthenticator;

      //
      menuItem = menu.Items.Cast<ToolStripItem>().FirstOrDefault(i => i.Name == "autoRefreshMenuItem") as ToolStripMenuItem;
      if (menuItem != null) {
        menuItem.Visible = !(auth.AuthenticatorData is HotpAuthenticator);
        menuItem.CheckState = auth.AutoRefresh ? CheckState.Checked : CheckState.Unchecked;
        menuItem.Enabled = !auth.AuthenticatorData.RequiresPassword &&
                           auth.AuthenticatorData.PasswordType != Authenticator.PasswordTypes.Explicit;
      }

      //
      menuItem = menu.Items.Cast<ToolStripItem>().FirstOrDefault(i => i.Name == "copyOnCodeMenuItem") as ToolStripMenuItem;
      if (menuItem != null) menuItem.CheckState = auth.CopyOnCode ? CheckState.Checked : CheckState.Unchecked;
      //
      menuItem = menu.Items.Cast<ToolStripItem>().FirstOrDefault(i => i.Name == "iconMenuItem") as ToolStripMenuItem;
      if (menuItem?.DropDownItems.Cast<ToolStripItem>().FirstOrDefault(i => i.Name == "iconMenuItem_default") is
          ToolStripMenuItem subItem) subItem.CheckState = CheckState.Checked;
      foreach (ToolStripItem iconItem in menuItem.DropDownItems) {
        if (iconItem is ToolStripMenuItem toolStripItem && toolStripItem.Tag is string tag) {
          if (string.IsNullOrEmpty(tag) && string.IsNullOrEmpty(auth.Skin)) {
            toolStripItem.CheckState = CheckState.Checked;
          }
          else if (string.Equals(tag, auth.Skin)) {
            toolStripItem.CheckState = CheckState.Checked;
          }
          else {
            toolStripItem.CheckState = CheckState.Unchecked;
          }
        }
      }
    }

    private void ProcessMenu(ToolStripItem menuItem) {
      var item = CurrentItem;
      if (item?.Authenticator?.AuthenticatorData == null) {
        return;
      }
      var auth = item.Authenticator;

      // shortcut keys run items without the menu being opened, so their state must be updated and respected here
      SetContextMenuItems();
      if (!menuItem.Available || !menuItem.Enabled) {
        return;
      }

      // check and perform each menu
      switch (menuItem.Name) {
        case "setPasswordMenuItem": {
            // check if the authenticated is still protected
            var wasProtected = UnprotectAuthenticator(item, out var prompted);
            if (wasProtected == DialogResult.Cancel) {
              return;
            }

            try {
              // an authenticator unlocked earlier (its code is displayed) must not have its password changed or removed without it
              if (!prompted && auth.AuthenticatorData.PasswordType == Authenticator.PasswordTypes.Explicit &&
                  !ConfirmPassword(auth.AuthenticatorData.VerifyPassword)) {
                return;
              }

              // show the new password form
              string password;
              using (var form = new SetPasswordForm()) {
                if (form.ShowDialog(Parent as Form) != DialogResult.OK) {
                  return;
                }
                password = form.Password;
              }

              // set the encryption
              if (!string.IsNullOrEmpty(password)) {
                auth.AuthenticatorData.SetEncryption(Authenticator.PasswordTypes.Explicit, password);
                // can't have auto refresh on
                auth.AutoRefresh = false;

                item.UnprotectCount = 0;
                item.DisplayUntil = DateTime.MinValue;
                item.LastUpdate = DateTime.MinValue;
                item.LastCode = null;
              }
              else {
                auth.AuthenticatorData.SetEncryption(Authenticator.PasswordTypes.None);
              }

              // make sure authenticator is saved
              auth.MarkChanged();
              RefreshCurrentItem();
            }
            finally {
              if (wasProtected == DialogResult.OK) {
                ProtectAuthenticator(item);
              }
            }

            break;
          }

        case "showCodeMenuItem": {
            // check if the authenticated is still protected
            if (UnprotectAuthenticator(item) == DialogResult.Cancel) {
              return;
            }

            // reduce unprotect count if already displayed
            if (item.DisplayUntil != DateTime.MinValue) {
              ProtectAuthenticator(item);
            }

            item.LastCode = auth.CurrentCode;
            item.LastUpdate = DateTime.Now;
            item.DisplayUntil = DateTime.Now.AddSeconds(10);
            RefreshCurrentItem();
            break;
          }

        case "copyCodeMenuItem": {
            // check if the authenticated is still protected
            var wasProtected = UnprotectAuthenticator(item);
            if (wasProtected == DialogResult.Cancel) {
              return;
            }

            try {
              // an auto-refreshing item's last code is only updated when painted, so it may have expired
              auth.CopyCodeToClipboard(Parent as Form, auth.AutoRefresh ? null : item.LastCode, true);
            }
            finally {
              if (wasProtected == DialogResult.OK) {
                ProtectAuthenticator(item);
              }
            }

            break;
          }

        case "autoRefreshMenuItem": {
            auth.AutoRefresh = !auth.AutoRefresh;
            item.LastUpdate = DateTime.Now;
            item.DisplayUntil = DateTime.MinValue;
            RefreshCurrentItem();
            break;
          }

        case "copyOnCodeMenuItem": {
            auth.CopyOnCode = !auth.CopyOnCode;
            break;
          }

        case "showGoogleSecretMenuItem": {
            // check if the authenticated is still protected
            var wasProtected = UnprotectAuthenticator(item, out var prompted);
            if (wasProtected == DialogResult.Cancel) {
              return;
            }

            try {
              // the secret key is shown only after a password is entered now: the authenticator's own, otherwise the main one
              if (!prompted) {
                Func<string, bool> checkPassword = null;
                if (auth.AuthenticatorData.PasswordType == Authenticator.PasswordTypes.Explicit) {
                  // unlocked earlier while its code is displayed, so no password has been asked yet
                  checkPassword = auth.AuthenticatorData.VerifyPassword;
                }
                else if (Parent is MainForm mainForm && (mainForm.Config.PasswordType & Authenticator.PasswordTypes.Explicit) != 0) {
                  checkPassword = mainForm.Config.IsPassword;
                }

                if (checkPassword != null && !ConfirmPassword(checkPassword)) {
                  return;
                }
              }

              // show the secret key for Google authenticator
              using (var form = new ShowSecretKeyForm { CurrentAuthenticator = auth }) {
                form.ShowDialog(Parent as Form);
              }
            }
            finally {
              if (wasProtected == DialogResult.OK) {
                ProtectAuthenticator(item);
              }
            }

            break;
          }

        case "deleteMenuItem": {
            if (MainForm.ConfirmDialog(Parent as Form, $"Are you sure you want to delete the '{auth.Name}' authenticator?\nThis will permanently remove it and you may no longer be able to access your account.", MessageBoxButtons.YesNo,
                  MessageBoxIcon.Exclamation, MessageBoxDefaultButton.Button2) == DialogResult.Yes) {
              var index = item.Index;
              Items.Remove(item);
              ItemRemoved?.Invoke(this, item);
              if (index >= Items.Count) {
                index = Items.Count - 1;
              }

              CurrentItem = Items.Count != 0 ? Items[index] as ListItem : null;
              // reset the correct indexes of our items
              for (var i = 0; i < Items.Count; i++) {
                ((ListItem) Items[i]).Index = i;
              }
            }

            break;
          }

        case "renameMenuItem": {
            var x = MARGIN_LEFT + iconSize + ICON_MARGIN_RIGHT;
            var y = ItemHeight * item.Index - TopIndex * ItemHeight + labelMarginTop;
            RenameTextbox.Location = new Point(x, y);
            RenameTextbox.Text = auth.Name;
            RenameTextbox.Tag = item;
            RenameTextbox.Visible = true;
            RenameTextbox.Focus();
            break;
          }

        default:
          if (menuItem.Name.Equals("iconMenuItem_File")) {
            // other..choose an image file
            var ofd = new OpenFileDialog {
              AddExtension = true,
              CheckFileExists = true,
              DefaultExt = "png",
              //InitialDirectory = Updater.CurrentFileLocation,
              FileName = string.Empty,
              Filter = "PNG Image Files (*.png)|*.png|GIF Image Files (*.gif)|*.gif|All Files (*.*)|*.*",
              RestoreDirectory = true,
              ShowReadOnly = false,
              Title = "Load Icon Image (48x48)"
            };
            if (ofd.ShowDialog(this) != DialogResult.OK)
              return;

            try {
              // get the image and create an icon if not already the right size
              using (var iconImage = (Bitmap)Image.FromFile(ofd.FileName)) {
                if (iconImage.Width != iconSize || iconImage.Height != iconSize) {
                  using (var scaled = new Bitmap(iconSize, iconSize)) {
                    using (var g = Graphics.FromImage(scaled)) {
                      g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                      g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                      g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                      g.DrawImage(iconImage, new Rectangle(0, 0, iconSize, iconSize));
                    }
                    auth.Icon = scaled;
                  }
                }
                else {
                  auth.Icon = iconImage;
                }
                RefreshCurrentItem();
              }
            }
            catch (Exception ex) {
              MessageBox.Show(Parent as Form, $"Error loading image file: {ex.Message}",
                Updater.ApplicationName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
          }
          else if (menuItem.Name.StartsWith("iconMenuItem_")) {
            var tagValue = menuItem.Tag as string;
            if (string.IsNullOrEmpty(tagValue)) {
              var issuer = auth.AuthenticatorData?.Issuer ?? auth.Name;
              if (issuer != null)
                auth.Skin = AuthHelper.DetectIconByIssuer(issuer);
            }
            else {
              auth.Skin = tagValue.Length != 0 ? tagValue : null;
            }
            RefreshCurrentItem();
          }
          break;
      }
    }

    public string GetItemCode(ListItem item, Screen screen = null) {
      var auth = item.Authenticator;

      // check if the authenticated is still protected
      var wasProtected = UnprotectAuthenticator(item, screen);
      if (wasProtected == DialogResult.Cancel) {
        return null;
      }

      try {
        return auth.CurrentCode;
      }
      finally {
        if (wasProtected == DialogResult.OK) {
          ProtectAuthenticator(item);
        }
      }
    }

    private void RefreshCurrentItem() {
      RefreshItem(CurrentItem);
    }

    private void RefreshItem(ListItem item) {
      // var hasVScroll = Height < Items.Count * ItemHeight;
      var y = ItemHeight * item.Index - ItemHeight * TopIndex;
      var rect = new Rectangle(0, y, Width, Height);
      Invalidate(rect, false);
    }

    private static void Lighten(Bitmap bmp, int amount) {
      for (var y = 0; y < bmp.Height; y++) {
        for (var x = 0; x < bmp.Width; x++) {
          var c = bmp.GetPixel(x, y);
          var r = Math.Max(Math.Min(c.R + amount, 255), 0);
          var g = Math.Max(Math.Min(c.G + amount, 255), 0);
          var b = Math.Max(Math.Min(c.B + amount, 255), 0);
          bmp.SetPixel(x, y, Color.FromArgb(r, g, b));
        }
      }
    }

    #endregion

    #region Owner Draw

    public override Color BackColor {
      get => base.BackColor;
      set {
        if (BackColor != value) {
          backColorBrush?.Dispose();
          backColorBrush = new SolidBrush(value);
        }
        base.BackColor = value;
      }
    }

    public override Color ForeColor {
      get => base.ForeColor;
      set {
        if (ForeColor != value) {
          foreColorBrush?.Dispose();
          foreColorBrush = new SolidBrush(value);
        }
        base.ForeColor = value;
      }
    }

    public Color CodeColor {
      get => codeColor;
      set {
        if (codeColor != value) {
          codeBrush?.Dispose();
          codeBrush = new SolidBrush(value);
        }
        codeColor = value;
      }
    }

    public Color SelectedCodeColor {
      get => selectedCodeColor;
      set {
        if (selectedCodeColor != value) {
          selectedCodeBrush?.Dispose();
          selectedCodeBrush = new SolidBrush(value);
        }
        selectedCodeColor = value;
      }
    }

    public Color SelectedBackColor {
      get => selectedBackColor;
      set {
        if (selectedBackColor != value) {
          selectedBackBrush?.Dispose();
          selectedBackBrush = new SolidBrush(value);
        }
        selectedBackColor = value;
      }
    }

    public Color SelectedForeColor {
      get => selectedForeColor;
      set {
        if (selectedForeColor != value) {
          selectedForeBrush?.Dispose();
          selectedForeBrush = new SolidBrush(value);
        }
        selectedForeColor = value;
      }
    }

    public Color PieColor { get; set; } = SystemColors.ActiveCaption;

    public Color LineColor {
      get => lineColor;
      set {
        if (lineColor != value) {
          linePen?.Dispose();
          linePen = new Pen(value, 2);
        }
        lineColor = value;
      }
    }

    private Color codeColor = Color.Black;
    private Color selectedCodeColor = Color.Black;
    private Color selectedBackColor = Color.LightSteelBlue;
    private Color selectedForeColor = Color.LightSteelBlue;
    private Color lineColor = SystemColors.Control;

    private void ApplyColors() {
      backColorBrush?.Dispose();
      backColorBrush = new SolidBrush(BackColor);
      foreColorBrush?.Dispose();
      foreColorBrush = new SolidBrush(ForeColor);
      selectedBackBrush?.Dispose();
      selectedBackBrush = new SolidBrush(selectedBackColor);
      selectedForeBrush?.Dispose();
      selectedForeBrush = new SolidBrush(selectedForeColor);
      codeBrush?.Dispose();
      codeBrush = new SolidBrush(codeColor);
      selectedCodeBrush?.Dispose();
      selectedCodeBrush = new SolidBrush(selectedCodeColor);
      linePen?.Dispose();
      linePen = new Pen(lineColor, 2);
    }

    protected int GetMaxAvailableLabelWidth(int totalWidth) {
      return totalWidth - MARGIN_LEFT - iconSize - ICON_MARGIN_RIGHT - pieSize - MARGIN_RIGHT;
    }

    public void ResetItemsAutoWidth() {
      foreach (var item in Items.Cast<ListItem>()) {
        item.AutoWidth = 0;
      }
    }

    public int GetMaxItemWidth() {
      if (Items.Count == 0) return 0;
      var items = Items.Cast<ListItem>().Where(i => i.AutoWidth == 0).ToArray();
      if (items.Any()) {
        using (var g = CreateGraphics()) {
          foreach (var item in items) {
            var auth = item.Authenticator;
            var labelSize = g.MeasureString(auth.Name, labelFont);
            item.AutoWidth = MARGIN_LEFT + iconSize + ICON_MARGIN_RIGHT + (int)Math.Ceiling(labelSize.Width) + pieSize + MARGIN_RIGHT;
          }
        }
      }
      return Items.Cast<ListItem>().Max(i => i.AutoWidth);
    }

    protected override void DefWndProc(ref Message m) {
      if (!ReadOnly || ((m.Msg <= 0x0200 || m.Msg >= 0x020E)
                        && (m.Msg <= 0x0100 || m.Msg >= 0x0109)
                        && m.Msg != 0x2111
                        && m.Msg != 0x87)) {
        base.DefWndProc(ref m);
      }
    }

    private Color GetAverageColor(ListItem listItem, Color backColor, Color foreColor) {
      if (listItem.Authenticator.AverageColor == Color.Empty) return PieColor;
      // Check contrast with backColor. If too close, return foreColor.
      // Simple Euclidean distance in RGB space. Threshold 100 is a rough estimate for "close" in 0-255 range.
      var dist = Math.Sqrt(Math.Pow(listItem.Authenticator.AverageColor.R - backColor.R, 2) + Math.Pow(listItem.Authenticator.AverageColor.G - backColor.G, 2) + Math.Pow(listItem.Authenticator.AverageColor.B - backColor.B, 2));
      return dist < 100 ? foreColor : listItem.Authenticator.AverageColor;
    }

    protected void OnDrawItem(DrawItemEventArgs e, Rectangle clipRect) {
      // no need to draw nothing
      if (Items.Count == 0 || e.Index < 0)
        return;
      if (!(Items[e.Index] is ListItem item)) return;

      var auth = item.Authenticator;

      // if the item is being dragged, we draw a blank placeholder
      if (item.Dragging) {
        if (!clipRect.IntersectsWith(e.Bounds)) return;
        e.Graphics.DrawRectangle(linePen, e.Bounds);
        e.Graphics.FillRectangle(backColorBrush, e.Bounds);
        return;
      }

      // draw the requested item
      var showCode = auth.AutoRefresh || item.DisplayUntil > DateTime.Now;

      e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

      if (e.State == DrawItemState.Selected)
        e.Graphics.FillRectangle(selectedBackBrush, e.Bounds);

      var currentBack = e.State == DrawItemState.Selected ? SelectedBackColor : BackColor;
      var currentFore = e.State == DrawItemState.Selected ? SelectedForeColor : ForeColor;

      var rect = new Rectangle(e.Bounds.X + MARGIN_LEFT, e.Bounds.Y + marginTop, iconSize, iconSize);
      if (clipRect.IntersectsWith(rect) && auth.Icon != null) {
        e.Graphics.DrawImage(auth.Icon, rect.Left, rect.Top, rect.Width, rect.Height);
      }

      var label = auth.Name;
      var labelSize = e.Graphics.MeasureString(label, labelFont);
      var labelMaxWidth = GetMaxAvailableLabelWidth(e.Bounds.Width);
      if (labelSize.Width > labelMaxWidth) {
        var newLabel = new StringBuilder(label + "...");
        while ((labelSize = e.Graphics.MeasureString(newLabel.ToString(), labelFont)).Width > labelMaxWidth) {
          newLabel.Remove(newLabel.Length - 4, 1);
        }

        label = newLabel.ToString();
      }

      rect = new Rectangle(e.Bounds.X + MARGIN_LEFT + iconSize + ICON_MARGIN_RIGHT, e.Bounds.Y + labelMarginTop,
        labelMaxWidth, (int) labelSize.Height);
      if (clipRect.IntersectsWith(rect)) {
        e.Graphics.DrawString(label, labelFont,
          e.State == DrawItemState.Selected ? selectedForeBrush : foreColorBrush,
          rect);
      }

      string code;
      if (showCode) {
        try {
          // we aren't auto refresh we just keep the same code up for the 10 seconds so it doesn't change even crossing the 30s boundary
          if (!auth.AutoRefresh) {
            code = item.LastCode ?? auth.CurrentCode;
          }
          else {
            code = auth.CurrentCode;
            // the first code shown for an item (at startup or when it reappears after filtering) is not a new code
            if (item.LastCode != null && code != item.LastCode && auth.CopyOnCode) {
              // remember the code first, as copying may pump messages and repaint this item again
              item.LastCode = code;
              auth.CopyCodeToClipboard(Parent as Form, code);
            }
          }

          item.LastCode = code;
          if (code != null && code.Length > 5) {
            code = code.Insert(code.Length / 2, " ");
          }
        }
        catch (EncryptedSecretDataException) {
          code = NO_CODE_TEXT;
        }
      }
      else {
        code = NO_CODE_TEXT;
      }

      var codeSize = e.Graphics.MeasureString(code, e.Font);
      var codeVertShift = (int) (labelSize.Height + (e.Bounds.Height - labelSize.Height - codeSize.Height) / 2);
      rect = new Rectangle(e.Bounds.X + MARGIN_LEFT + iconSize + ICON_MARGIN_RIGHT,
        e.Bounds.Y + codeVertShift,
        (int) codeSize.Width, (int) codeSize.Height);
      if (clipRect.IntersectsWith(rect)) {
        e.Graphics.DrawString(code, e.Font,
          e.State == DrawItemState.Selected ? selectedCodeBrush : codeBrush,
          rect.Location);
      }

      // draw the refresh image or pie
      rect = new Rectangle(e.Bounds.X + e.Bounds.Width - (MARGIN_RIGHT + pieSize),
        e.Bounds.Y + pieMarginTop,
        pieSize, pieSize);
      if (clipRect.IntersectsWith(rect)) {
        if (auth.AutoRefresh) {
          var remainingMs = auth.AuthenticatorData.Period * 1000L -
                            Authenticator.CurrentTime % (auth.AuthenticatorData.Period * 1000L);
          var tillUpdate = (int) Math.Round(remainingMs / 1000.0);
          var sweepAngle = (int) Math.Round((1.0 - remainingMs / (auth.AuthenticatorData.Period * 1000.0)) * PIE_SWEEPANGLE);

          var iconColor = GetAverageColor(item, currentBack, currentFore);
          using (var customPiePen = new Pen(iconColor))
          using (var customPieBrush = new SolidBrush(iconColor))
          using (var customArcPen = new Pen(customPieBrush, progressSize)) {
            e.Graphics.DrawEllipse(customPiePen, rect.Left, rect.Top, pieSize, pieSize);
            e.Graphics.DrawArc(customArcPen, rect.Left, rect.Top, pieSize, pieSize, PIE_STARTANGLE,
              sweepAngle);
          }

          var secondsText = $"{tillUpdate}";
          var secondsSize = e.Graphics.MeasureString(secondsText, pieFont);
          e.Graphics.DrawString(secondsText, pieFont, foreColorBrush,
            rect.Left + (pieSize - secondsSize.Width) / 2,
            rect.Top + (pieSize - secondsSize.Height) / 2);
        }
        else {
          if (showCode) {
            var totalTime = item.DisplayUntil.Subtract(item.LastUpdate).TotalMilliseconds;
            var remainingTime = item.DisplayUntil.Subtract(DateTime.Now).TotalMilliseconds;
            var tillUpdate = (int) Math.Max(0, Math.Round(remainingTime / 1000.0));
            var sweepAngle = (int) Math.Round((1.0 - remainingTime / totalTime) * PIE_SWEEPANGLE);

            var iconColor = GetAverageColor(item, currentBack, currentFore);
            using (var customPiePen = new Pen(iconColor))
            using (var customPieBrush = new SolidBrush(iconColor))
            using (var customArcPen = new Pen(customPieBrush, progressSize)) {
              e.Graphics.DrawEllipse(customPiePen, rect.Left, rect.Top, pieSize, pieSize);
              e.Graphics.DrawArc(customArcPen, rect.Left, rect.Top, pieSize, pieSize,
                PIE_STARTANGLE, sweepAngle);
            }

            var secondsText = $"{tillUpdate}";
            var secondsSize = e.Graphics.MeasureString(secondsText, pieFont);
            e.Graphics.DrawString(secondsText, pieFont, foreColorBrush,
              rect.Left + (pieSize - secondsSize.Width) / 2,
              rect.Top + (pieSize - secondsSize.Height) / 2);
          }
          else if (auth.AuthenticatorData?.RequiresPassword == true) {
            e.Graphics.DrawImage(Properties.Resources.RefreshIconWithLock, rect);
          }
          else {
            e.Graphics.DrawImage(Properties.Resources.RefreshIcon, rect);
          }
        }
      }

      if (showCode) {
        double progress;
        if (auth.AutoRefresh) {
          var remainingMs = auth.AuthenticatorData.Period * 1000L -
                            Authenticator.CurrentTime % (auth.AuthenticatorData.Period * 1000L);
          progress = remainingMs / (auth.AuthenticatorData.Period * 1000.0);
        }
        else {
          var totalTime = item.DisplayUntil.Subtract(item.LastUpdate).TotalMilliseconds;
          var remainingTime = item.DisplayUntil.Subtract(DateTime.Now).TotalMilliseconds;
          progress = remainingTime / totalTime;
        }

        var iconColor = GetAverageColor(item, currentBack, currentFore);
        using (var progressPen = new Pen(iconColor, progressSize)) {
          var y = e.Bounds.Y + codeVertShift + (int) codeSize.Height - progressSize / 3;
          var left = e.Bounds.X + MARGIN_LEFT + iconSize + ICON_MARGIN_RIGHT;
          e.Graphics.DrawLine(progressPen, left, y, left + (int) (codeSize.Width * progress), y);
        }
      }

      // draw the separating line
      rect = e.Bounds with {
        X = e.Bounds.X + MARGIN_LEFT,
        Y = e.Bounds.Y + ItemHeight - 1,
        Width = e.Bounds.Width - MARGIN_LEFT * 2,
        Height = 1
      };
      if (clipRect.IntersectsWith(rect)) {
        e.Graphics.DrawLine(linePen, rect.Left, rect.Top, rect.Right, rect.Bottom);
      }
    }

    protected override void OnPaint(PaintEventArgs e) {

      var region = new Region(e.ClipRectangle);
      e.Graphics.FillRegion(backColorBrush, region);
      if (Items.Count > 0) {
        for (var i = 0; i < Items.Count; ++i) {
          var iRect = GetItemRectangle(i);
          if (e.ClipRectangle.IntersectsWith(iRect)) {
            if ((SelectionMode == SelectionMode.One && SelectedIndex == i)
                || (SelectionMode == SelectionMode.MultiSimple && SelectedIndices.Contains(i))
                || (SelectionMode == SelectionMode.MultiExtended && SelectedIndices.Contains(i))) {
              var ea = new DrawItemEventArgs(e.Graphics, Font, iRect, i,
                DrawItemState.Selected, ForeColor, BackColor);
              OnDrawItem(ea, e.ClipRectangle);
              base.OnDrawItem(ea);
            }
            else {
              var ea = new DrawItemEventArgs(e.Graphics, Font, iRect, i,
                DrawItemState.Default, ForeColor, BackColor);
              OnDrawItem(ea, e.ClipRectangle);
              base.OnDrawItem(ea);
            }

            region.Complement(iRect);
          }
        }
      }

      base.OnPaint(e);
      region.Dispose();

      // the dragged item image is drawn last, over the rows
      if (draggedBitmap != null && draggedBitmapRect != Rectangle.Empty && e.ClipRectangle.IntersectsWith(draggedBitmapRect)) {
        e.Graphics.DrawImageUnscaled(draggedBitmap, draggedBitmapRect.Location);
      }
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        backColorBrush?.Dispose();
        foreColorBrush?.Dispose();
        codeBrush?.Dispose();
        selectedCodeBrush?.Dispose();
        selectedBackBrush?.Dispose();
        selectedForeBrush?.Dispose();
        linePen?.Dispose();
        labelFont?.Dispose();
        pieFont?.Dispose();
        draggedBitmap?.Dispose();
        renameTextbox?.Dispose();
      }
      base.Dispose(disposing);
    }

    #endregion

    //protected override void OnSelectedIndexChanged(EventArgs e) {
    //  base.OnSelectedIndexChanged(e);
    //  Invalidate();
    //}

    protected override void OnSelectedValueChanged(EventArgs e) {
      base.OnSelectedValueChanged(e);
      CurrentItem = Items.Count > 0 && SelectedIndex >=0 && SelectedIndex < Items.Count
        ? Items[SelectedIndex] as ListItem
        : null;
      Invalidate();
    }
  }
}
