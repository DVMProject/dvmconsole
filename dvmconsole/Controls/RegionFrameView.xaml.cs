// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2026 DVMProject Authors
*
*/

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using RegionFrame = dvmconsole.SettingsManager.RegionFrame;

namespace dvmconsole.Controls
{
    /// <summary>Only the two handles receive input. Resources remain siblings on the tab canvas.</summary>
    public partial class RegionFrameView : Grid
    {
        private readonly RegionFrame frame;
        private readonly Action save;

        public RegionFrameView(RegionFrame frame, Action save)
        {
            InitializeComponent();
            this.frame = frame;
            this.save = save;
            ApplyGeometry();
            UpdateCaption();
            MoveHandle.DragDelta += MoveOrResize;
            ResizeHandle.DragDelta += MoveOrResize;
            MoveHandle.DragCompleted += FinishDrag;
            ResizeHandle.DragCompleted += FinishDrag;
        }

        public void SetLocked(bool locked)
        {
            if (locked)
            {
                MoveHandle.CancelDrag();
                ResizeHandle.CancelDrag();
            }
            IsHitTestVisible = !locked;
            ResizeHandle.Visibility = locked ? Visibility.Collapsed : Visibility.Visible;
        }

        public void UpdateCaption()
        {
            Caption.Background = RegionFrameWindow.GetBrush(frame.Color);
            LabelText.Foreground = Brushes.Black;
            LabelText.Text = frame.Label;
        }

        private void ApplyGeometry()
        {
            Canvas.SetLeft(this, frame.X);
            Canvas.SetTop(this, frame.Y);
            Width = frame.Width;
            Height = frame.Height;
        }

        private void MoveOrResize(object sender, DragDeltaEventArgs e)
        {
            if (Parent is not Canvas canvas || !IsHitTestVisible)
                return;

            double left = Canvas.GetLeft(this);
            double top = Canvas.GetTop(this);
            if (sender == MoveHandle)
            {
                double x = MainWindow.SnapToLayoutGrid(left + e.HorizontalChange);
                double y = MainWindow.SnapToLayoutGrid(top + e.VerticalChange);
                Canvas.SetLeft(this, Math.Clamp(x, 0, Math.Max(0, canvas.ActualWidth - Width)));
                Canvas.SetTop(this, Math.Clamp(y, 0, Math.Max(0, canvas.ActualHeight - Height)));
            }
            else
            {
                Width = Math.Clamp(MainWindow.SnapToLayoutGrid(Width + e.HorizontalChange), RegionFrame.MinimumWidth,
                    Math.Max(RegionFrame.MinimumWidth, canvas.ActualWidth - left));
                Height = Math.Clamp(MainWindow.SnapToLayoutGrid(Height + e.VerticalChange), RegionFrame.MinimumHeight,
                    Math.Max(RegionFrame.MinimumHeight, canvas.ActualHeight - top));
            }
        }

        private void FinishDrag(object sender, DragCompletedEventArgs e)
        {
            if (e.Canceled || !IsHitTestVisible)
            {
                ApplyGeometry();
                return;
            }

            CommitPosition();
            frame.Width = Width;
            frame.Height = Height;
            save();
        }

        internal void CommitPosition()
        {
            frame.X = Canvas.GetLeft(this);
            frame.Y = Canvas.GetTop(this);
        }
    }
}
