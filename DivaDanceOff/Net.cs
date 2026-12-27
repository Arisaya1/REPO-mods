using RepoModKit;

namespace DivaDanceOff
{
    /// <summary>
    /// RaiseEvent codes. Start/Round/Mimic/Kill/Dance/End go host -> everyone, Ack/Pick go victim -> host.
    /// </summary>
    internal static class Net
    {
        internal const byte Start = 131, Round = 132, Pick = 133, Mimic = 134, Kill = 135, End = 136, Dance = 137, Ack = 138;

        internal static void Register()
        {
            NetEvents.Register(Start, EncounterClient.OnStart);
            NetEvents.Register(Round, EncounterClient.OnRound);
            NetEvents.Register(Mimic, EncounterClient.OnMimic);
            NetEvents.Register(Kill, EncounterClient.OnKill);
            NetEvents.Register(Dance, EncounterClient.OnDance);
            NetEvents.Register(End, EncounterClient.OnEnd, true);   // cleanup always applies
            NetEvents.Register(Ack, EncounterHost.OnAck);
            NetEvents.Register(Pick, EncounterHost.OnPick);
        }
    }
}
