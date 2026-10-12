namespace XiaoQiangPet.Services;

public readonly record struct GomokuMove(int Row, int Column);

public sealed class GomokuAi
{
    public const int BoardSize = 15;
    public const int Empty = 0;
    public const int Human = 1;
    public const int Pet = 2;

    private static readonly (int Row, int Column)[] Directions =
    [
        (1, 0),
        (0, 1),
        (1, 1),
        (1, -1)
    ];

    private readonly Random _random = new();

    public GomokuMove ChooseMove(int[,] board, double mercy = 0.28)
    {
        var candidates = new List<ScoredMove>();
        var center = (BoardSize - 1) / 2;

        for (var row = 0; row < BoardSize; row++)
        {
            for (var column = 0; column < BoardSize; column++)
            {
                if (board[row, column] != Empty || !HasNeighbor(board, row, column)) continue;

                var attack = ScoreMove(board, row, column, Pet);
                var defense = ScoreMove(board, row, column, Human);
                var centerBias = 14 - Math.Abs(row - center) - Math.Abs(column - center);
                var score = Math.Max(attack, defense + 18) + centerBias;
                candidates.Add(new ScoredMove(new GomokuMove(row, column), attack, defense, score));
            }
        }

        if (candidates.Count == 0) return new GomokuMove(center, center);

        var winningMove = candidates
            .Where(candidate => candidate.Attack >= 1_000_000)
            .OrderByDescending(candidate => candidate.Score)
            .FirstOrDefault();
        if (winningMove.Move != default) return winningMove.Move;

        var mustBlock = candidates
            .Where(candidate => candidate.Defense >= 1_000_000)
            .OrderByDescending(candidate => candidate.Score)
            .FirstOrDefault();
        if (mustBlock.Move != default) return mustBlock.Move;

        var ranked = candidates
            .OrderByDescending(candidate => candidate.Score)
            .Take(8)
            .ToList();

        if (_random.NextDouble() < mercy)
        {
            var playful = ranked
                .Where(candidate => candidate.Defense < 48_000)
                .OrderByDescending(candidate => candidate.Attack * 1.15 + candidate.Score * 0.18 + _random.Next(0, 650))
                .Take(4)
                .ToList();

            if (playful.Count > 0)
            {
                return playful[_random.Next(playful.Count)].Move;
            }
        }

        var pickFrom = _random.NextDouble() < 0.18 && ranked.Count > 2
            ? ranked.Skip(1).Take(Math.Min(3, ranked.Count - 1)).ToList()
            : ranked.Take(Math.Min(3, ranked.Count)).ToList();
        return pickFrom[_random.Next(pickFrom.Count)].Move;
    }

    public static bool HasWinner(int[,] board, int player)
    {
        for (var row = 0; row < BoardSize; row++)
        {
            for (var column = 0; column < BoardSize; column++)
            {
                if (board[row, column] != player) continue;
                if (Directions.Any(direction => CountLine(board, row, column, direction.Row, direction.Column, player) >= 5))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool IsFull(int[,] board)
    {
        for (var row = 0; row < BoardSize; row++)
        {
            for (var column = 0; column < BoardSize; column++)
            {
                if (board[row, column] == Empty) return false;
            }
        }

        return true;
    }

    private static int ScoreMove(int[,] board, int row, int column, int player)
    {
        var score = 0;
        foreach (var direction in Directions)
        {
            var forward = CountSide(board, row, column, direction.Row, direction.Column, player, out var openForward);
            var backward = CountSide(board, row, column, -direction.Row, -direction.Column, player, out var openBackward);
            var total = forward + backward + 1;
            var openEnds = (openForward ? 1 : 0) + (openBackward ? 1 : 0);
            score = Math.Max(score, PatternScore(total, openEnds));
        }

        return score;
    }

    private static int PatternScore(int stones, int openEnds) => stones switch
    {
        >= 5 => 1_000_000,
        4 when openEnds == 2 => 120_000,
        4 when openEnds == 1 => 48_000,
        3 when openEnds == 2 => 9_000,
        3 when openEnds == 1 => 2_200,
        2 when openEnds == 2 => 900,
        2 when openEnds == 1 => 220,
        _ => 35
    };

    private static int CountSide(int[,] board, int row, int column, int rowDelta, int columnDelta, int player, out bool openEnded)
    {
        var count = 0;
        var currentRow = row + rowDelta;
        var currentColumn = column + columnDelta;
        while (IsInside(currentRow, currentColumn) && board[currentRow, currentColumn] == player)
        {
            count++;
            currentRow += rowDelta;
            currentColumn += columnDelta;
        }

        openEnded = IsInside(currentRow, currentColumn) && board[currentRow, currentColumn] == Empty;
        return count;
    }

    private static int CountLine(int[,] board, int row, int column, int rowDelta, int columnDelta, int player)
    {
        var count = 0;
        while (IsInside(row, column) && board[row, column] == player)
        {
            count++;
            row += rowDelta;
            column += columnDelta;
        }

        return count;
    }

    private static bool HasNeighbor(int[,] board, int row, int column)
    {
        for (var rowOffset = -2; rowOffset <= 2; rowOffset++)
        {
            for (var columnOffset = -2; columnOffset <= 2; columnOffset++)
            {
                if (rowOffset == 0 && columnOffset == 0) continue;
                var neighborRow = row + rowOffset;
                var neighborColumn = column + columnOffset;
                if (IsInside(neighborRow, neighborColumn) && board[neighborRow, neighborColumn] != Empty)
                {
                    return true;
                }
            }
        }

        return row == 7 && column == 7;
    }

    private static bool IsInside(int row, int column) =>
        row >= 0 && row < BoardSize && column >= 0 && column < BoardSize;

    private readonly record struct ScoredMove(GomokuMove Move, int Attack, int Defense, int Score);
}
