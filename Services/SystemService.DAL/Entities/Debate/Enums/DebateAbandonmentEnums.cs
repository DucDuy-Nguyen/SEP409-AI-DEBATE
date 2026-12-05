namespace SystemService.DAL.Entities.Debate.Enums
{
    public enum PlayerConnectionStatus
    {
        Connected = 0,
        Disconnected = 1,
        LeftMatch = 2,
        Reconnecting = 3
    }

    public enum PlayerDisconnectReason
    {
        None = 0,
        VoluntaryLeave = 1,
        UnexpectedDisconnect = 2
    }

    public enum AbandonmentConditionType
    {
        None = 0,
        OnePlayerAbsent = 1,
        WholeTeamAbsent = 2,
        BothSidesAbsent = 3
    }

    public enum MatchCompletionReason
    {
        None = 0,
        NormalCompletion = 1,
        Forfeit = 2,
        CancelledDueToAbandonment = 3
    }
}

