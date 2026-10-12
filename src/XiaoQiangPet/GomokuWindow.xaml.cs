using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using XiaoQiangPet.Services;
using Point = System.Windows.Point;

namespace XiaoQiangPet;

public partial class GomokuWindow : Window
{
    private const double BoardPadding = 31;
    private const double CellSize = 30;
    private const double StoneSize = 23;
    private const double ClickRadius = CellSize * 0.62;

    private readonly GomokuAi _ai = new();
    private readonly int[,] _board = new int[GomokuAi.BoardSize, GomokuAi.BoardSize];
    private readonly Stack<(GomokuMove Move, int Player)> _history = new();
    private readonly Random _random = new();
    private readonly string _petName;
    private GomokuMove? _hoverMove;
    private bool _gameOver;
    private bool _petThinking;

    public GomokuWindow(string petName)
    {
        InitializeComponent();
        _petName = string.IsNullOrWhiteSpace(petName) ? "小强" : petName.Trim();
        TitleText.Text = $"和{_petName}下五子棋";
        Restart();
    }

    private void BoardCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_gameOver || _petThinking) return;
        var point = e.GetPosition(BoardCanvas);
        if (!TryPointToMove(point, out var move) || _board[move.Row, move.Column] != GomokuAi.Empty) return;

        Place(move, GomokuAi.Human, animate: true);
        if (FinishIfNeeded(GomokuAi.Human)) return;

        _petThinking = true;
        StatusText.Text = $"{_petName}思考中。";
        HintText.Text = _random.NextDouble() < 0.45 ? "它看了一眼你，又看了一眼棋盘。" : "小强正在假装深思熟虑。";
        var timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(360 + _random.Next(0, 360))
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var petMove = _ai.ChooseMove(_board, mercy: 0.34);
            Place(petMove, GomokuAi.Pet, animate: true);
            _petThinking = false;
            FinishIfNeeded(GomokuAi.Pet);
            if (!_gameOver) StatusText.Text = "轮到你了。";
            if (!_gameOver) HintText.Text = PetMoveHint();
        };
        timer.Start();
    }

    private void BoardCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_gameOver || _petThinking)
        {
            _hoverMove = null;
            DrawBoard();
            return;
        }

        var point = e.GetPosition(BoardCanvas);
        _hoverMove = TryPointToMove(point, out var move) && _board[move.Row, move.Column] == GomokuAi.Empty
            ? move
            : null;
        DrawBoard();
    }

    private void BoardCanvas_MouseLeave(object sender, MouseEventArgs e)
    {
        _hoverMove = null;
        DrawBoard();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_history.Count == 0) return;
        RemoveLastMove();
        if (_history.Count > 0 && _history.Peek().Player == GomokuAi.Human)
        {
            RemoveLastMove();
        }

        _gameOver = false;
        _petThinking = false;
        _hoverMove = null;
        DrawBoard();
        StatusText.Text = "悔一步。重新想想也不丢人。";
        HintText.Text = $"{_petName}把刚才的表情收回去了。";
    }

    private void Restart_Click(object sender, RoutedEventArgs e) => Restart();

    private void Restart()
    {
        Array.Clear(_board);
        _history.Clear();
        _gameOver = false;
        _petThinking = false;
        _hoverMove = null;
        StatusText.Text = "你执黑先下。";
        HintText.Text = $"{_petName}执白。它会认真下，但偶尔也会给你一点机会。";
        DrawBoard();
    }

    private void Place(GomokuMove move, int player, bool animate = false)
    {
        _board[move.Row, move.Column] = player;
        _history.Push((move, player));
        DrawBoard();
        if (animate) AnimateStone(move);
    }

    private void RemoveLastMove()
    {
        var item = _history.Pop();
        _board[item.Move.Row, item.Move.Column] = GomokuAi.Empty;
    }

    private bool FinishIfNeeded(int player)
    {
        if (GomokuAi.HasWinner(_board, player))
        {
            _gameOver = true;
            if (player == GomokuAi.Human)
            {
                StatusText.Text = "你赢了。";
                HintText.Text = $"{_petName}盯着棋盘沉默了三秒。";
            }
            else
            {
                StatusText.Text = $"{_petName}赢了。";
                HintText.Text = "脸很严肃，棋也很硬。";
            }
            return true;
        }

        if (GomokuAi.IsFull(_board))
        {
            _gameOver = true;
            StatusText.Text = "平局。";
            HintText.Text = $"{_petName}决定把这盘算作互相给面子。";
            return true;
        }

        return false;
    }

    private bool TryPointToMove(Point point, out GomokuMove move)
    {
        var column = (int)Math.Round((point.X - BoardPadding) / CellSize);
        var row = (int)Math.Round((point.Y - BoardPadding) / CellSize);
        move = new GomokuMove(row, column);
        if (row < 0 || row >= GomokuAi.BoardSize || column < 0 || column >= GomokuAi.BoardSize) return false;

        var x = BoardPadding + column * CellSize;
        var y = BoardPadding + row * CellSize;
        var distance = Math.Sqrt(Math.Pow(point.X - x, 2) + Math.Pow(point.Y - y, 2));
        return distance <= ClickRadius;
    }

    private void DrawBoard()
    {
        BoardCanvas.Children.Clear();
        DrawGrid();
        DrawStarPoints();
        DrawHoverPreview();
        DrawStones();
    }

    private void DrawGrid()
    {
        var brush = new SolidColorBrush(Color.FromRgb(93, 67, 35));
        for (var index = 0; index < GomokuAi.BoardSize; index++)
        {
            var offset = BoardPadding + index * CellSize;
            BoardCanvas.Children.Add(new Line
            {
                X1 = BoardPadding,
                Y1 = offset,
                X2 = BoardPadding + (GomokuAi.BoardSize - 1) * CellSize,
                Y2 = offset,
                Stroke = brush,
                StrokeThickness = index is 0 or 14 ? 1.35 : 0.9,
                IsHitTestVisible = false
            });
            BoardCanvas.Children.Add(new Line
            {
                X1 = offset,
                Y1 = BoardPadding,
                X2 = offset,
                Y2 = BoardPadding + (GomokuAi.BoardSize - 1) * CellSize,
                Stroke = brush,
                StrokeThickness = index is 0 or 14 ? 1.35 : 0.9,
                IsHitTestVisible = false
            });
        }
    }

    private void DrawStarPoints()
    {
        foreach (var row in new[] { 3, 7, 11 })
        {
            foreach (var column in new[] { 3, 7, 11 })
            {
                var dot = new Ellipse
                {
                    Width = 6,
                    Height = 6,
                    Fill = new SolidColorBrush(Color.FromRgb(87, 62, 33)),
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(dot, BoardPadding + column * CellSize - 3);
                Canvas.SetTop(dot, BoardPadding + row * CellSize - 3);
                BoardCanvas.Children.Add(dot);
            }
        }
    }

    private void DrawStones()
    {
        for (var row = 0; row < GomokuAi.BoardSize; row++)
        {
            for (var column = 0; column < GomokuAi.BoardSize; column++)
            {
                var player = _board[row, column];
                if (player == GomokuAi.Empty) continue;
                DrawStone(row, column, player);
            }
        }
    }

    private void DrawHoverPreview()
    {
        if (_hoverMove is not { } move) return;

        var preview = new Ellipse
        {
            Width = StoneSize,
            Height = StoneSize,
            StrokeThickness = 1.2,
            Stroke = new SolidColorBrush(Color.FromArgb(160, 20, 22, 24)),
            Fill = new SolidColorBrush(Color.FromArgb(58, 20, 22, 24)),
            IsHitTestVisible = false
        };
        Canvas.SetLeft(preview, BoardPadding + move.Column * CellSize - StoneSize / 2);
        Canvas.SetTop(preview, BoardPadding + move.Row * CellSize - StoneSize / 2);
        BoardCanvas.Children.Add(preview);
    }

    private void DrawStone(int row, int column, int player)
    {
        var stone = new Ellipse
        {
            Width = StoneSize,
            Height = StoneSize,
            StrokeThickness = 1,
            Stroke = player == GomokuAi.Human
                ? new SolidColorBrush(Color.FromRgb(18, 20, 22))
                : new SolidColorBrush(Color.FromRgb(166, 151, 128)),
            Fill = player == GomokuAi.Human
                ? new RadialGradientBrush(Color.FromRgb(72, 76, 80), Color.FromRgb(12, 13, 14))
                : new RadialGradientBrush(Color.FromRgb(255, 252, 241), Color.FromRgb(216, 205, 184)),
            IsHitTestVisible = false
        };
        Canvas.SetLeft(stone, BoardPadding + column * CellSize - StoneSize / 2);
        Canvas.SetTop(stone, BoardPadding + row * CellSize - StoneSize / 2);
        BoardCanvas.Children.Add(stone);
    }

    private void AnimateStone(GomokuMove move)
    {
        var stone = BoardCanvas.Children
            .OfType<Ellipse>()
            .LastOrDefault(element =>
                Math.Abs(Canvas.GetLeft(element) - (BoardPadding + move.Column * CellSize - StoneSize / 2)) < 0.1 &&
                Math.Abs(Canvas.GetTop(element) - (BoardPadding + move.Row * CellSize - StoneSize / 2)) < 0.1);
        if (stone is null) return;

        stone.Opacity = 0.2;
        stone.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = new ScaleTransform(0.58, 0.58);
        stone.RenderTransform = scale;

        var ease = new BackEase { Amplitude = 0.28, EasingMode = EasingMode.EaseOut };
        stone.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(170)));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(210)) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(210)) { EasingFunction = ease });
    }

    private string PetMoveHint()
    {
        var lines = new[]
        {
            "小强下完以后假装没看你。",
            "它好像留了个小口子。也可能不是故意的。",
            "这一步有点认真，但没有很过分。",
            "它把爪子收回去了。轮到你。",
            "小强：我只是随便放一下。"
        };
        return lines[_random.Next(lines.Length)];
    }
}
