namespace XiaoQiangPet.Services;

public enum HomeActivity { None, Box, Window, Bed, Cuddle, Keepsake, InspectWindow, InspectBox, InspectSofa, Sniff, PickBell, Tidy, TourWindow, TourBox, TourBed, ShopDoor, ShopCounter, ShopDrawing, CozyInteraction }
public enum HomePhase { None, Approaching, Entering, Staying, Leaving }
public sealed record HomeVisit(HomeActivity Activity, double AttendedSeconds, bool UserInitiated, bool BedtimePetted);

// Scene-independent routine logic: no window, sound, disk access or wall-clock timer.
public sealed class HomeRoutine
{
    public HomeActivity Activity { get; private set; }
    public HomePhase Phase { get; private set; }
    public double Target { get; private set; }
    public double Progress => Math.Clamp(_elapsed / (Phase == HomePhase.Leaving ? 0.8 : 1.0), 0, 1);
    public bool Busy => Phase != HomePhase.None;
    public double AttendedSeconds { get; private set; }
    private double _elapsed, _exitFrom;
    private bool _user;
    private bool _petted;
    private (HomeActivity Activity, bool User, double Target)? _pending;
    public Queue<HomeVisit> Completed { get; } = new();

    private static double Ease(double t) => t * t * (3 - 2 * t);
    public double Elevation => Phase switch {
        HomePhase.Entering when Activity == HomeActivity.Window => -116 * Ease(Progress) - 28 * Math.Sin(Math.PI * Progress),
        HomePhase.Staying when Activity == HomeActivity.Window => -116,
        HomePhase.Leaving => _exitFrom * (1 - Ease(Progress)),
        _ => 0
    };

    public void Request(HomeActivity activity, bool user, double? target = null)
    {
        if (activity == HomeActivity.None) { Stop(); return; }
        var x = target ?? activity switch { HomeActivity.Window => 75, HomeActivity.Box => 535, HomeActivity.Bed => 875, HomeActivity.Keepsake => 475, _ => 390 };
        if (Busy) { _pending = (activity, user, x); BeginLeaving(); return; }
        Begin(activity, user, x);
    }
    private void Begin(HomeActivity activity, bool user, double target)
    {
        Activity = activity; Phase = HomePhase.Approaching; Target = Math.Clamp(target, 10, 875);
        _elapsed = 0; AttendedSeconds = 0; _user = user; _petted = false;
    }
    private void BeginLeaving()
    {
        if (Phase is HomePhase.Leaving or HomePhase.None) return;
        _exitFrom = Elevation; Phase = HomePhase.Leaving; _elapsed = 0;
    }
    public void Stop() { _pending = null; BeginLeaving(); }
    public void ForgetLearning() { _user = false; _petted = false; Completed.Clear(); }
    public void PetBeforeSleep() { if (Activity == HomeActivity.Bed && Phase is HomePhase.Entering or HomePhase.Staying) _petted = true; }
    public void Clear()
    {
        _pending = null; Phase = HomePhase.None; Activity = HomeActivity.None; _elapsed = 0;
    }
    public void Update(double dt, double position, double velocity)
    {
        if (!Busy || !double.IsFinite(dt) || dt <= 0) return;
        dt = Math.Min(dt, 0.1);
        if (Phase == HomePhase.Approaching) {
            if (Math.Abs(position - Target) < 2 && Math.Abs(velocity) < 3) { Phase = HomePhase.Entering; _elapsed = 0; }
            return;
        }
        _elapsed += dt;
        if (Phase == HomePhase.Entering && _elapsed >= (Activity == HomeActivity.CozyInteraction ? 0.18 : 1)) { Phase = HomePhase.Staying; _elapsed = 0; }
        else if (Phase == HomePhase.Staying) {
            AttendedSeconds += dt;
            var duration = Activity == HomeActivity.CozyInteraction ? 0.7 : Activity >= HomeActivity.InspectWindow ? 2.6 : Activity == HomeActivity.Bed ? 24 : Activity == HomeActivity.Box ? 10 : 9;
            if (_elapsed >= duration) BeginLeaving();
        } else if (Phase == HomePhase.Leaving && _elapsed >= (Activity == HomeActivity.CozyInteraction ? 0.15 : 0.8)) {
            Completed.Enqueue(new(Activity, AttendedSeconds, _user, _petted));
            var pending = _pending;
            Clear();
            if (pending is { } next) Begin(next.Activity, next.User, next.Target);
        }
    }
}
