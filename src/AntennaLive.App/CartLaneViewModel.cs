using AntennaLive.Audio;
using AntennaLive.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

/// <summary>Une voie du cart wall dans le pied de la fenêtre (CW-07) : sortie, niveau et arrêt propres à la voie.</summary>
public sealed class CartLaneViewModel : ObservableObject
{
    private readonly MeterBallistics ballistics;

    internal CartLaneViewModel(CartLane lane, MeterBallistics ballistics)
    {
        Lane = lane;
        Player = CartLanes.Player(lane);
        Letter = lane.ToString();
        this.ballistics = ballistics;
    }

    public CartLane Lane { get; }
    public PlayerId Player { get; }
    public string Letter { get; }
    public string Output { get; private set => SetProperty(ref field, value); } = "";
    public MeterReading Level { get; private set => SetProperty(ref field, value); }
    public bool IsPlaying { get; private set => SetProperty(ref field, value); }
    public string StopText => string.Format(CartWallText.StopLane, Letter);

    internal void Refresh(RoutingMatrix routing, bool mixed, PlayerSnapshot snapshot)
    {
        int left = routing[Player];
        Output = mixed
            ? string.Format(CartWallText.LaneMix, Letter)
            : string.Format(CartWallText.LaneOutput, Letter, left, left + 1);
        Level = ballistics.Update();
        IsPlaying = snapshot.State is PlayerState.Playing or PlayerState.Ending;
    }
}

public static class CartLanes
{
    public static IReadOnlyList<CartLane> All { get; } = [CartLane.A, CartLane.B, CartLane.C, CartLane.D];

    public static PlayerId Player(CartLane lane) => lane switch
    {
        CartLane.A => PlayerId.WallA,
        CartLane.B => PlayerId.WallB,
        CartLane.C => PlayerId.WallC,
        CartLane.D => PlayerId.WallD,
        _ => throw new ArgumentOutOfRangeException(nameof(lane))
    };
}
