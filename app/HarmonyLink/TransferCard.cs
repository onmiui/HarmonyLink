using System;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace HarmonyLink;

public sealed class TransferCard
{
	private readonly TextBlock title;

	private readonly TextBlock stateText;

	private readonly TextBlock meta;

	private readonly Border track;

	private readonly Border fill;

	private double fraction;

	private long knownTotal;

	public string Id { get; }

	public Border Root { get; }

	public string Status { get; private set; }

	public event Action<string>? Removed;

	public TransferCard(string id, Peer? peer, string state, string? headline = null)
	{
		Id = id;
		Status = state;
		title = new TextBlock
		{
			Text = (headline ?? (((object)peer == null) ? "传输任务" : ("发往 " + peer.Name))),
			FontSize = 12.0,
			FontWeight = FontWeights.SemiBold,
			Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 31, 35, 40)),
			TextTrimming = TextTrimming.CharacterEllipsis
		};
		stateText = new TextBlock
		{
			FontSize = 11.0,
			Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 138, 144, 153)),
			VerticalAlignment = VerticalAlignment.Center
		};
		meta = new TextBlock
		{
			FontSize = 10.0,
			Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 138, 144, 153))
		};
		fill = new Border
		{
			Height = 6.0,
			HorizontalAlignment = HorizontalAlignment.Left,
			CornerRadius = new CornerRadius(3.0),
			Background = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 10, 89, 247))
		};
		track = new Border
		{
			Height = 6.0,
			Margin = new Thickness(0.0, 5.0, 0.0, 0.0),
			CornerRadius = new CornerRadius(3.0),
			Background = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 226, 229, 233)),
			Child = fill
		};
		track.SizeChanged += delegate(object _, SizeChangedEventArgs e)
		{
			fill.Width = Math.Max(0.0, e.NewSize.Width * fraction);
		};
		Grid grid = new Grid
		{
			ColumnSpacing = 4.0
		};
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		Button button = new Button
		{
			Content = new FontIcon
			{
				Glyph = "\ue711",
				FontSize = 9.0
			},
			Width = 20.0,
			Height = 20.0,
			Padding = new Thickness(0.0),
			Background = new SolidColorBrush(Colors.Transparent),
			BorderThickness = new Thickness(0.0),
			Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 160, 166, 174)),
			VerticalAlignment = VerticalAlignment.Center
		};
		ToolTipService.SetToolTip(button, "从记录中移除");
		button.Click += delegate
		{
			this.Removed?.Invoke(Id);
		};
		Grid.SetColumn(title, 0);
		Grid.SetColumn(stateText, 1);
		Grid.SetColumn(button, 2);
		grid.Children.Add(title);
		grid.Children.Add(stateText);
		grid.Children.Add(button);
		StackPanel stackPanel = new StackPanel
		{
			Spacing = 2.0
		};
		stackPanel.Children.Add(grid);
		stackPanel.Children.Add(track);
		stackPanel.Children.Add(meta);
		Root = new Border
		{
			Child = stackPanel,
			Padding = new Thickness(0.0, 6.0, 0.0, 8.0)
		};
	}

	public void Apply(string state, long done, long total, string? reason)
	{
		Status = state;
		if (total > 0)
		{
			knownTotal = total;
		}
		if (total <= 0 && knownTotal > 0)
		{
			total = knownTotal;
		}
		if (total > 0)
		{
			fraction = Math.Clamp((double)done / (double)total, 0.0, 1.0);
			fill.Width = Math.Max(0.0, track.ActualWidth * fraction);
		}
		switch (state)
		{
		case "sending":
			stateText.Text = ((total <= 0) ? "等待对方确认" : ((done >= total) ? "等待手机确认…" : ("发送中 " + MainWindow.Percent(done, total))));
			meta.Text = ((total > 0) ? (MainWindow.Size(done) + " / " + MainWindow.Size(total)) : "");
			break;
		case "sent":
			stateText.Text = "已完成";
			stateText.Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 46, 160, 88));
			fill.Background = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 46, 160, 88));
			fraction = 1.0;
			fill.Width = Math.Max(0.0, track.ActualWidth);
			meta.Text = ((total > 0) ? MainWindow.Size(total) : "");
			break;
		case "receiving":
			stateText.Text = ((total > 0) ? ("接收中 " + MainWindow.Percent(done, total)) : "接收中");
			meta.Text = ((total > 0) ? (MainWindow.Size(done) + " / " + MainWindow.Size(total)) : "");
			break;
		case "received":
			stateText.Text = "已完成";
			stateText.Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 46, 160, 88));
			fill.Background = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 46, 160, 88));
			fraction = 1.0;
			fill.Width = Math.Max(0.0, track.ActualWidth);
			meta.Text = ((total > 0) ? MainWindow.Size(total) : "");
			break;
		case "rejected":
			stateText.Text = "已拒绝";
			stateText.Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 138, 144, 153));
			fill.Width = 0.0;
			meta.Text = "";
			break;
		case "declined":
			stateText.Text = "对方已拒绝";
			meta.Text = reason ?? "";
			break;
		case "cancelled":
			stateText.Text = "已取消";
			break;
		case "failed":
			stateText.Text = "发送失败";
			stateText.Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 190, 60, 60));
			meta.Text = reason ?? "华为分享";
			break;
		default:
			stateText.Text = "等待对方确认";
			break;
		}
	}
}
