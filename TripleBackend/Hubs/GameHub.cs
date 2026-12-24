using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using TripleBackend.Authorization;
using TripleBackend.Services;

namespace TripleBackend.Hubs;

public sealed record HelloResponse(string UserId, string Email, DateTimeOffset ServerTime, int OnlineCount);

public sealed record QueueStatus(string State, int Position, int QueueLength);

/// <summary>
/// Deliberately carries no e-mail address. The opponent is a stranger the server paired at
/// random, and an address is both more identifying than a first name and useful for account
/// attacks. Our own logs still record e-mails; they just do not travel to the other player.
/// </summary>
/// <summary>
/// <paramref name="OpponentIsFriend"/> decides whether the in-match menu offers to add them.
/// Nothing is revealed by it: a player already knows who their friends are. The opponent's
/// identity still does not travel — asking to be friends goes through the server, which reads
/// the opponent off the match.
///
/// <paramref name="FriendState"/> is the same question with its in-between answers, from this
/// player's side: "none", "outgoing" (they asked), "incoming" (they were asked) or "friends".
/// A yes/no was enough while the menu only offered "add friend"; it now also has to know when
/// the button should read as a request already out, or as one waiting to be accepted.
/// <paramref name="OpponentIsFriend"/> stays for builds already installed.
///
/// <paramref name="OpponentReported"/>: this player reported the opponent within the last week
/// (ReportService.RepeatWindow), so the menus say "reported" instead of offering it again.
/// Per side, like the block.
///
/// <paramref name="OpponentPicture"/> and <paramref name="OpponentCountry"/>: the photo in the
/// corner and the two letters before the name. Null when the account has none.
/// </summary>
public sealed record MatchFound(string MatchId, string OpponentName, bool YouStart, bool OpponentIsFriend,
                                bool ChatOff, bool OpponentBlocked, string FriendState,
                                bool OpponentReported, string? OpponentPicture, string? OpponentCountry);

/// <summary>An invitation arriving from a friend.</summary>
public sealed record GameInvite(string InviteId, string FromUsername);

/// <summary>
/// Entry point for multiplayer. A signed-in account is all it takes: nothing about paying
/// is checked here, because multiplayer is not something membership buys. What it used to
/// check was the free week, and that is gone.
/// </summary>
[Authorize]
public sealed class GameHub(
    IOnlineTracker onlineTracker,
    IProfileWatchers profileWatchers,
    IMatchmakingService matchmaking,
    IMatchFlowService flow,
    IRematchService rematch,
    IUserService users,
    IFriendshipService friends,
    IBlockService blocks,
    IInviteService invites,
    IMatchStarter starter,
    IChatMemory chat,
    IReportService reports,
    IAfterMatchChat afterChat,
    IAdminAlerts adminAlerts,
    ILogger<GameHub> logger) : Hub
{
    /// <summary>
    /// Asks the last opponent for another game. Returns "waiting" when the offer is recorded
    /// and the opponent has not answered, "matched" when they already asked and the new match
    /// is starting, and "unavailable" when there is nobody to ask — they went back to the
    /// menu, dropped, or the match ended because they walked out of it.
    /// </summary>
    public async Task<string> RequestRematch()
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        var request = rematch.Request(userId.Value, Context.ConnectionId);

        if (request.State == RematchState.Waiting)
        {
            // Said on the other end screen, the way asking to keep talking is: the user wanted
            // the player who is being asked to see it rather than find out by pressing too.
            // To the user, not the socket, for the reason ContinueChat gives.
            var other = request.PlayerA!.UserId == userId.Value ? request.PlayerB! : request.PlayerA!;
            await Clients.User(other.UserId.ToString()).SendAsync("OpponentWantsRematch");
            return "waiting";
        }

        if (request.State != RematchState.Ready) return "unavailable";

        // The series carries on rather than a new one opening: five games are counted across
        // the whole rematch chain, not per hand.
        var match = matchmaking.CreateMatch(request.PlayerA!, request.PlayerB!, request.Series);
        await starter.StartAsync(match, Context.ConnectionAborted);

        return "matched";
    }

    /// <summary>
    /// Leaves the end-of-match screen. Cancels any rematch offer and tells the opponent, so
    /// their rematch button stops promising a game that can no longer happen.
    /// </summary>
    public async Task LeaveRematch()
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        // Logged here rather than only in the service, because the service cannot tell a
        // player who pressed the main menu button from one whose socket simply dropped, and
        // that is exactly what has to be told apart when reading a two-device test back.
        logger.LogInformation("LeaveRematch from user {UserId}", userId);

        await CancelRematchAsync(userId.Value);

        // The same press leaves the end screen, and the conversation on it with it.
        await CloseAfterMatchChatAsync(userId.Value);
    }

    private async Task CancelRematchAsync(Guid userId)
    {
        var cancelled = rematch.Cancel(userId);
        if (cancelled is null) return;

        await Clients.Client(cancelled.Opponent.ConnectionId).SendAsync("RematchDeclined");

        // Nobody is playing another hand, so the series stops here and whoever is ahead has
        // won it. Not a forfeit: declining a rematch is an ordinary way to stop, and the
        // player who declines may well be the one in front.
        await flow.CloseSeriesAsync(cancelled.Series, SeriesEndReason.Declined);
    }

    /// <summary>
    /// Plays a card. Every rule check happens server side; the client's copy of the game
    /// is only a rendering of what the server already decided.
    /// </summary>
    public async Task<string> PlayCard(CardDto card)
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        var match = matchmaking.FindMatchFor(userId.Value);
        if (match is null) throw new HubException("Aktif mac yok");

        var error = await flow.PlayAsync(match, userId.Value, card.ToCard());
        return error.ToString();
    }

    //An honest client sends one of these only when its board has drifted, which is a bug and
    //should never happen. Both numbers are bounds on text we do not control: a handful of
    //lines is enough to read a drift back, and a client stuck in a loop must not be able to
    //fill the journal or write a paragraph into a single entry.
    private const int MaxDriftReportsPerMatch = 12;
    private const int MaxDriftReportLength = 700;

    /// <summary>
    /// A client saying its board had drifted from the state we sent it, and what it put right.
    ///
    /// Nothing is done with it. The server's game is authoritative and was already correct,
    /// and the client has repaired itself before this arrives — the report exists only to be
    /// written down. It is written down because the drift is a client bug that no test has
    /// reproduced: it has been seen once, on a player's phone, and a message the client logs
    /// locally is a message nobody will ever read.
    /// </summary>
    public Task ReportBoardDrift(string report)
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        if (string.IsNullOrWhiteSpace(report)) return Task.CompletedTask;

        // No match, no board to have drifted. Also what keeps the count below meaningful:
        // without a match there is nothing to bound the reports against.
        var match = matchmaking.FindMatchFor(userId.Value);
        if (match is null) return Task.CompletedTask;

        if (Interlocked.Increment(ref match.DriftReports) > MaxDriftReportsPerMatch)
            return Task.CompletedTask;

        // The text comes off the wire, so it is cut to length and flattened first: line breaks
        // would let a client forge log lines of its own. It travels as a parameter rather than
        // being formatted into the template for the same reason.
        var text = report.Length > MaxDriftReportLength ? report[..MaxDriftReportLength] : report;
        text = text.Replace('\r', ' ').Replace('\n', ' ');

        logger.LogWarning("Board drift reported by {Player} in match {MatchId}: {Report}",
            match.PlayerFor(match.IsPlayerA(userId.Value)).Email, match.Id, text);

        return Task.CompletedTask;
    }

    //Bounded the way a drift report is, and for the same reason: this comes off the wire from a
    //client that is beyond our reach once a build is in players' hands. Our own box stops long
    //before it -- its limit is what fits two lines, around eighty characters of Turkish -- so
    //text arriving at this length was not typed into it.
    private const int MaxChatLength = ChatText.MaxLength;

    //Enough for a conversation and not enough for a flood. Saying something takes opening the
    //box, typing and sending, which is seconds; and the bubble it lands in stays up for three,
    //so anything quicker than this would only be replacing itself unread.
    private static readonly TimeSpan ChatInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Passes a line of chat to the player across the table.
    ///
    /// The opponent is read off the match rather than named by the caller, the same rule the
    /// friend request follows: a client is never told who it is playing beyond a display name,
    /// and this must not become the way to find out. It also means a message cannot be aimed at
    /// anyone but the person in the match.
    ///
    /// Nothing is stored. Chat is not part of the game and not part of the record; the last few
    /// lines of a pair are held in memory for a while (ChatMemory), and the only chat that ever
    /// reaches the database is chat somebody reports (ReportOpponent).
    ///
    /// Silent when there is no match, when the text is empty, or when it arrives too soon after
    /// the last one. A player has said what they said either way, and there is nothing useful to
    /// tell them about a message the server declined to carry.
    /// </summary>
    public async Task SendChat(string message)
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        if (string.IsNullOrWhiteSpace(message)) return;

        var match = matchmaking.FindMatchFor(userId.Value);

        //No match: the two may be on the end screen, having both asked to keep talking.
        if (match is null)
        {
            await SendAfterMatchChat(userId.Value, message);
            return;
        }

        //Refused for both players once either has switched chat off. Both clients hide their
        //own way in, so nothing ought to arrive here -- but once a build is in players' hands
        //the code sending this is beyond our reach, and the match is the only place the switch
        //can actually be enforced. Same reasoning as the length and interval bounds below.
        if (Volatile.Read(ref match.Series.ChatOff) != 0) return;

        var isA = match.IsPlayerA(userId.Value);
        var now = DateTimeOffset.UtcNow.Ticks;

        var last = isA ? Interlocked.Read(ref match.LastChatA)
                       : Interlocked.Read(ref match.LastChatB);

        if (now - last < ChatInterval.Ticks) return;

        if (isA) Interlocked.Exchange(ref match.LastChatA, now);
        else Interlocked.Exchange(ref match.LastChatB, now);

        var text = CleanChat(message);
        if (text.Length == 0) return;

        var opponent = match.Opponent(userId.Value);

        //Held in memory for a while, in case one of the two reports the other. Not written
        //anywhere: see ChatMemory, and the Report model for the only place chat is ever stored.
        chat.Record(userId.Value, opponent.UserId, text);

        await Clients.Client(opponent.ConnectionId).SendAsync("ChatMessage", text);
    }

    /// <summary>
    /// Cut to length and flattened before it travels. The line breaks are not about the journal
    /// here but about the other player's screen: the box that draws this holds two lines and
    /// decides where they break, and a newline arriving inside the text would take that decision
    /// away from it.
    /// </summary>
    private static string CleanChat(string message) => ChatText.Clean(message);

    /// <summary>
    /// A message on the end screen, between two players who both asked to keep talking. Same
    /// bounds as in a match -- length, interval, the series' chat switch -- held by the pair
    /// rather than the match, which no longer exists.
    /// </summary>
    private async Task SendAfterMatchChat(Guid userId, string message)
    {
        var text = CleanChat(message);
        if (text.Length == 0) return;

        var to = afterChat.Recipient(userId, ChatInterval);
        if (to is null) return;

        chat.Record(userId, to.Value, text);

        await Clients.User(to.Value.ToString()).SendAsync("ChatMessage", text);
    }

    /// <summary>
    /// Asks to keep talking on the end screen. The user's feature: the other player is shown
    /// that they are being asked, and when both have asked, both screens clear for chat.
    ///
    /// Answers "waiting" (the other one has been told), "started" (they had already asked --
    /// this side starts on the answer, the other on AfterMatchChatStarted), or "unavailable"
    /// (no pair: the match was not played to the end, someone left, or chat is off).
    ///
    /// Addressed to the user rather than a connection: the end screen can outlast a reconnect,
    /// and the pair holds accounts, not sockets.
    /// </summary>
    public async Task<string> ContinueChat()
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        var (state, opponentId) = afterChat.Want(userId.Value);

        switch (state)
        {
            case AfterMatchChatState.Waiting:
                await Clients.User(opponentId.ToString()).SendAsync("OpponentWantsChat");
                return "waiting";

            case AfterMatchChatState.Started:
                logger.LogInformation("After-match chat started by {Player}", userId.Value);
                await Clients.User(opponentId.ToString()).SendAsync("AfterMatchChatStarted");
                return "started";

            default:
                return "unavailable";
        }
    }

    /// <summary>
    /// The end-screen conversation is over because this player left it. The other one is told,
    /// so their screen stops offering or holding a chat with nobody on the other end.
    /// </summary>
    private async Task CloseAfterMatchChatAsync(Guid userId)
    {
        var other = afterChat.Close(userId);
        if (other is null) return;

        await Clients.User(other.Value.ToString()).SendAsync("AfterMatchChatEnded");
    }

    /// <summary>
    /// Closes chat for this match, for both players.
    ///
    /// One-way and unilateral by design: either player can decide the conversation is over, and
    /// the other is told rather than asked. A channel only one side is listening to is not a
    /// channel, so leaving the other end open would let somebody talk to a wall -- which is
    /// exactly what the first version did, and what the caption promised it would not.
    ///
    /// Nothing is stored. The switch lives on the Match, so it dies with the match; there is no
    /// standing decision about this opponent here. That is still step 5's job.
    ///
    /// The opponent is read from the match rather than named by the caller, the same rule
    /// SendChat and AddOpponentAsFriend follow: this endpoint must not become a way of learning
    /// who the opponent is.
    /// </summary>
    public async Task DisableChat()
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        var match = matchmaking.FindMatchFor(userId.Value);
        if (match is null) return;

        //Idempotent, and this guard is the whole of it: a client that presses twice, or both
        //players pressing in the same instant, must not turn into two notifications. Exchange
        //rather than a read-then-write so the loser of that race returns here.
        if (Interlocked.Exchange(ref match.Series.ChatOff, 1) != 0) return;

        logger.LogInformation("Chat disabled in series {SeriesId}", match.Series.Id);

        await Clients.Client(match.Opponent(userId.Value).ConnectionId)
                     .SendAsync("ChatDisabled");
    }

    /// <summary>
    /// Blocks the opponent, and closes chat with them for the rest of the series.
    ///
    /// The match carries on. Deliberately: cancelling it would be a free way out for whoever
    /// was losing -- always better than resigning -- and ending it against the blocker would
    /// reward harassment. So a block costs the game nothing and only closes the channel.
    ///
    /// The opponent is read from the match rather than named by the caller, the rule SendChat
    /// and AddOpponentAsFriend follow: this endpoint must not become a way of learning who the
    /// opponent is. It also means a block can only ever be aimed at the person being played.
    ///
    /// They are told exactly what DisableChat tells them and nothing more, so being blocked
    /// looks the same from across the table as having chat closed. Not telling them would say
    /// more, not less: no note where a note belongs reads as something other than a plain
    /// closing.
    /// </summary>
    public async Task BlockOpponent()
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        var match = matchmaking.FindMatchFor(userId.Value);
        if (match is null) return;

        var opponent = match.Opponent(userId.Value);

        await blocks.BlockAsync(userId.Value, opponent.UserId, Context.ConnectionAborted);

        logger.LogInformation("Block from {Player} on opponent in series {SeriesId}",
            userId.Value, match.Series.Id);

        // Chat goes with it, and only the first one through says so -- the same guard
        // DisableChat uses, for the same reason: two presses must not become two notices.
        if (Interlocked.Exchange(ref match.Series.ChatOff, 1) != 0) return;

        await Clients.Client(opponent.ConnectionId).SendAsync("ChatDisabled");
    }

    /// <summary>
    /// Reports the player across the table, or the one just played, and blocks them.
    ///
    /// Two places call it: the match menu, and the end-of-match screen. On the end screen the
    /// match is already gone from the table, so the opponent is taken from ChatMemory's record of
    /// who this player last played. Either way the opponent is read on this side, never named by
    /// the caller -- the rule SendChat and BlockOpponent follow: a client is not told who it is
    /// playing, and an endpoint taking a name here would become the way to find out.
    ///
    /// Answers "reported", "friends" (a friend cannot be blocked, so cannot be reported -- the
    /// client does not offer it), or "none" when there is nobody recent to report.
    ///
    /// In a live match chat closes with it, exactly as a block closes it: the opponent sees the
    /// same note they would for a plain closing, and is never told they were reported.
    /// </summary>
    /// <summary>
    /// The profile this player has open, by name, or none (null or empty) when they leave it.
    /// While it is open, the player it shows coming online or going off is sent to them as
    /// WatchedPresenceChanged, so the online word on the screen follows the truth. See
    /// ProfileWatchers for why that is no more than the profile already says.
    ///
    /// By name because that is all the profile of a non-friend carries. Nothing comes back: the
    /// caller learns no id, and a name that finds nobody simply watches nothing.
    /// </summary>
    public async Task WatchProfile(string? username)
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) return;

        var watched = await users.FindIdByUsernameAsync(username, Context.ConnectionAborted);

        if (watched is null || watched == userId) profileWatchers.Forget(userId.Value);
        else profileWatchers.Watch(userId.Value, watched.Value);
    }

    public async Task<string> ReportOpponent()
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        var match = matchmaking.FindMatchFor(userId.Value);

        Guid opponentId;
        Guid seriesId;
        string source;

        if (match is not null)
        {
            opponentId = match.Opponent(userId.Value).UserId;
            seriesId = match.Series.Id;
            source = "match";
        }
        else
        {
            var last = chat.LastOpponent(userId.Value);
            if (last is null) return "none";

            opponentId = last.Value.OpponentId;
            seriesId = last.Value.SeriesId;
            source = "end";
        }

        var outcome = await reports.ReportAsync(userId.Value, opponentId, source, seriesId,
                                                Context.ConnectionAborted);

        if (outcome == ReportOutcome.Friends) return "friends";
        if (outcome != ReportOutcome.Reported) return "none";

        // Chat goes with it while the match runs, and only the first one through says so -- the
        // guard DisableChat and BlockOpponent use, for the same reason.
        if (match is not null && Interlocked.Exchange(ref match.Series.ChatOff, 1) == 0)
        {
            await Clients.Client(match.Opponent(userId.Value).ConnectionId).SendAsync("ChatDisabled");
        }

        // On the end screen the two may still be talking. The same switch closes it, and the
        // other side hears what a match would have told them.
        if (match is null && afterChat.Silence(userId.Value) is Guid talkingTo)
        {
            await Clients.User(talkingTo.ToString()).SendAsync("ChatDisabled");
        }

        return "reported";
    }

    /// <summary>
    /// Reported by the player on turn once their board has finished animating. The move
    /// clock starts here rather than when the move became legal, so the fifteen seconds
    /// are fifteen seconds of actually being able to play.
    /// </summary>
    public async Task ReadyForTurn(int moveSequence)
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        var match = matchmaking.FindMatchFor(userId.Value);
        if (match is null) return;

        await flow.ReadyAsync(match, userId.Value, moveSequence);
    }

    /// <summary>
    /// The app is going to the background, said while the connection is still up. The phone
    /// will freeze it in a moment and the server would only find out when the connection timed
    /// out; told now, the absence and the clock start from the right moment.
    /// </summary>
    public async Task GoingAway()
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) return;

        var match = matchmaking.FindMatchFor(userId.Value);
        if (match is null) return;

        await flow.AwayAsync(match, userId.Value);
    }

    /// <summary>
    /// Back in the match after going away: "resumed" with the board sent again, "ended" when it
    /// finished in the meantime and the result has been sent again, "none" when there is nothing
    /// to come back to. <paramref name="matchId"/> is the match the client thinks it is in, so a
    /// stale client can never be put into a different one.
    /// </summary>
    public async Task<string> ResumeMatch(string matchId)
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) return "none";

        var match = matchmaking.FindMatchFor(userId.Value);

        if (match is not null && match.Id.ToString() == matchId)
        {
            // Before the board goes out, so this connection is in the group chat and the rest
            // reach it by.
            await Groups.AddToGroupAsync(Context.ConnectionId, match.GroupName);

            if (await flow.ResumeAsync(match, userId.Value, Context.ConnectionId)) return "resumed";
        }

        var ended = flow.RecentResultFor(userId.Value, matchId);
        if (ended is null) return "none";

        await Clients.Caller.SendAsync("MatchEnded", ended);
        return "ended";
    }

    /// <summary>
    /// The match this player is in, if one is still being played -- for a client that was
    /// closed, or crashed, and has been opened again before the absence ran out. Null otherwise.
    /// The client builds the board from this and then calls ResumeMatch, as any returning
    /// client does.
    /// </summary>
    public async Task<MatchFound?> CurrentMatch()
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) return null;

        var match = matchmaking.FindMatchFor(userId.Value);
        if (match is null || match.ResultSent) return null;

        return await starter.DescribeForAsync(match, userId.Value, Context.ConnectionAborted);
    }

    /// <summary>
    /// Deliberate exit from a live match, from the in-game menu. The outcome is the same as
    /// dropping the connection — whoever leaves loses — but it arrives while the leaver's
    /// client is still listening, so they are told they lost instead of quietly sliding
    /// back to the menu. Silent when there is no match to leave; a player who taps the
    /// button twice has not done anything wrong.
    /// </summary>
    public async Task LeaveMatch()
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        var match = matchmaking.FindMatchFor(userId.Value);
        if (match is null) return;

        await flow.ForfeitAsync(match, userId.Value);
    }

    /// <summary>
    /// Asks the player currently across the table to be friends. The opponent is read off the
    /// match rather than named by the caller: the client is never told who it is playing beyond
    /// a display name, and this endpoint must not become the way to find out.
    ///
    /// Returns the same words the REST endpoint does, so the client has one set to handle.
    /// </summary>
    public async Task<string> AddOpponentAsFriend()
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        var match = matchmaking.FindMatchFor(userId.Value);
        if (match is null) return "no_match";

        var opponent = match.Opponent(userId.Value);

        var ct = Context.ConnectionAborted;

        var outcome = await friends.RequestAsync(userId.Value, opponent.UserId, ct);

        logger.LogInformation("Friend request from {Player} to opponent {Opponent}: {Outcome}",
            match.PlayerFor(match.IsPlayerA(userId.Value)).Email, opponent.Email, outcome);

        // Being blocked is never told, so the asker hears what any request that goes unanswered
        // sounds like -- and the blocker hears nothing at all, which is the point of blocking.
        if (outcome == FriendRequestOutcome.BlockedByThem) return "sent";

        // Their friend list and social counter, wherever they happen to be looking.
        if (outcome is FriendRequestOutcome.Sent or FriendRequestOutcome.Accepted)
            await Clients.User(opponent.UserId.ToString()).SendAsync("FriendsChanged");

        // And both sides of the table, told where the pair now stands. The opponent needs it the
        // moment it happens, menu open or not: the button they are about to press says "add
        // friend" and should now say "accept". Read back from the row rather than derived from
        // the outcome, because two players pressing at once is exactly when the outcome and the
        // row disagree -- the one whose insert lost hears "already pending" while the row says
        // a request is waiting for them. The row is the one to believe, for both of them.
        if (outcome is FriendRequestOutcome.Sent or FriendRequestOutcome.Accepted
                    or FriendRequestOutcome.AlreadyPending or FriendRequestOutcome.AlreadyFriends)
        {
            var theirs = await friends.RelationAsync(opponent.UserId, userId.Value, ct);
            await Clients.Client(opponent.ConnectionId).SendAsync("OpponentFriendship", theirs.State);

            var mine = await friends.RelationAsync(userId.Value, opponent.UserId, ct);
            await Clients.Caller.SendAsync("OpponentFriendship", mine.State);
        }

        return Wire(outcome);
    }

    /// <summary>
    /// Invites a friend into a match. Fails quietly rather than loudly for anything the player
    /// cannot fix: a friend who just went offline or into a game is not an error.
    /// </summary>
    public async Task<string> InviteFriend(string friendUserId)
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        if (!Guid.TryParse(friendUserId, out var targetId)) return "not_found";

        if (!await friends.AreFriendsAsync(userId.Value, targetId, Context.ConnectionAborted))
            return "not_friends";

        if (!onlineTracker.IsOnline(targetId)) return "offline";

        // Inviting someone mid-match would put a second match in front of them.
        if (matchmaking.FindMatchFor(targetId) is not null) return "busy";
        if (matchmaking.FindMatchFor(userId.Value) is not null) return "busy";

        var email = Context.User?.FindFirst("email")?.Value ?? "";
        var displayName = await OpponentFacingNameAsync(userId.Value);

        var from = new MatchPlayer(userId.Value, email, Context.ConnectionId, displayName);
        var invite = invites.Create(from, targetId);

        await Clients.User(targetId.ToString())
            .SendAsync("GameInvite", new GameInvite(invite.Id.ToString(), displayName));

        logger.LogInformation("Invite {InviteId} sent by {From}", invite.Id, email);

        return "sent";
    }

    /// <summary>
    /// Accepts an invitation and starts the match. The invitation is consumed first, so two
    /// taps cannot build two matches out of one.
    /// </summary>
    public async Task<string> AcceptInvite(string inviteId)
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        if (!Guid.TryParse(inviteId, out var id)) return "gone";

        var invite = invites.Take(id, userId.Value);
        if (invite is null) return "gone";

        // The inviter may have queued or been invited themselves while this sat on screen.
        if (matchmaking.FindMatchFor(invite.From.UserId) is not null) return "busy";
        if (matchmaking.FindMatchFor(userId.Value) is not null) return "busy";

        var email = Context.User?.FindFirst("email")?.Value ?? "";
        var displayName = await OpponentFacingNameAsync(userId.Value);

        var accepter = new MatchPlayer(userId.Value, email, Context.ConnectionId, displayName);

        // Neither side keeps a place in the queue once they are in a match together.
        matchmaking.Leave(invite.From.UserId);
        matchmaking.Leave(userId.Value);

        // Same construction as the queue and a rematch: who leads, the fresh shoe and the
        // series all come from one place, so the three ways in cannot drift apart.
        var match = matchmaking.CreateMatch(invite.From, accepter);
        await starter.StartAsync(match, Context.ConnectionAborted);

        return "matched";
    }

    /// <summary>
    /// Turns an invitation down, or takes back one you sent. Answers with a word like the
    /// other endpoints rather than nothing: a client calling InvokeAsync&lt;string&gt; on a
    /// method that returns void fails at run time, and every other call here returns one.
    /// </summary>
    public async Task<string> DeclineInvite(string inviteId)
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        if (!Guid.TryParse(inviteId, out var id)) return "gone";

        var invite = invites.Take(id, userId.Value);
        if (invite is null) return "gone";

        // Tell whichever end did not do the declining.
        var other = invite.From.UserId == userId.Value ? invite.ToUserId : invite.From.UserId;

        await Clients.User(other.ToString()).SendAsync("InviteCancelled", invite.Id.ToString());

        return "declined";
    }

    private static string Wire(FriendRequestOutcome outcome) => outcome switch
    {
        FriendRequestOutcome.Sent => "sent",
        FriendRequestOutcome.Accepted => "accepted",
        FriendRequestOutcome.AlreadyFriends => "already_friends",
        FriendRequestOutcome.AlreadyPending => "already_pending",
        FriendRequestOutcome.Blocked => "blocked",
        FriendRequestOutcome.BlockedByThem => "sent",
        FriendRequestOutcome.NoSuchPlayer => "not_found",
        _ => "self"
    };

    public async Task<bool> SwapTrumpSeven()
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        var match = matchmaking.FindMatchFor(userId.Value);
        if (match is null) throw new HubException("Aktif mac yok");

        return await flow.SwapTrumpSevenAsync(match, userId.Value);
    }

    public override async Task OnConnectedAsync()
    {
        var userId = Context.User?.GetUserId();

        if (userId is not null && onlineTracker.Add(userId.Value))
        {
            await BroadcastOnlineCount();

            // After the tracker, never before: a friend told to look again would otherwise ask
            // while this player is still absent from it and be told the old answer.
            await BroadcastPresence(userId.Value);

            adminAlerts.PlayerOnline(userId.Value);
        }
        else
            await Clients.Caller.SendAsync("OnlineCount", onlineTracker.Count);

        logger.LogInformation("Hub connected: user {UserId}, online {Online}",
            userId, onlineTracker.Count);

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = Context.User?.GetUserId();

        if (userId is not null)
        {
            // Dropping out of the queue on disconnect keeps stale entries from ever
            // being paired with a real player.
            var match = matchmaking.HandleDisconnect(userId.Value, Context.ConnectionId);

            // A dropped connection in a live match is an absence, not a forfeit -- the user's
            // rule: a player who switched to another app has to be able to come back. The match
            // carries on and the sweep ends it if they are gone too long (see Absence).
            //
            // Only if this was the connection the match talks to. A player who came back on a
            // new connection has left the old one behind, and the server notices it is dead a
            // little later; that one going must not mark them away again.
            if (match is not null && match.PlayerFor(match.IsPlayerA(userId.Value)).ConnectionId == Context.ConnectionId)
                await flow.AwayAsync(match, userId.Value);

            // Dropping off the end screen kills the rematch offer too.
            await CancelRematchAsync(userId.Value);

            // And any conversation that was carrying on there.
            await CloseAfterMatchChatAsync(userId.Value);

            // Invitations this player sent or was sent die with the connection: accepting one
            // now would start a match against somebody who is no longer there.
            await starter.CancelInvitesForAsync(userId.Value);

            if (onlineTracker.Remove(userId.Value))
            {
                // Their last connection: whatever profile they had open is closed with it.
                profileWatchers.Forget(userId.Value);

                await BroadcastOnlineCount();
                await BroadcastPresence(userId.Value);
            }
        }

        if (exception is null)
            logger.LogInformation("Hub disconnected: user {UserId}", userId);
        else
            logger.LogWarning(exception, "Hub dropped: user {UserId}", userId);

        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>
    /// Round trip that proves the socket is up and the server resolved our identity.
    /// Server time lets the client measure clock offset, which the move timer will need.
    /// </summary>
    public HelloResponse Hello()
    {
        var userId = Context.User?.GetUserId() ?? Guid.Empty;
        var email = Context.User?.FindFirst("email")?.Value ?? "";

        return new HelloResponse(userId.ToString(), email, DateTimeOffset.UtcNow, onlineTracker.Count);
    }

    public int GetOnlineCount() => onlineTracker.Count;

    /// <summary>
    /// Enters the FIFO queue. If someone was already waiting, both are paired
    /// immediately and each receives MatchFound.
    /// </summary>
    public async Task<QueueStatus> JoinQueue()
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        var email = Context.User?.FindFirst("email")?.Value ?? "";

        // A player without a name can be matched and rated, but cannot be found on the
        // leaderboard, added as a friend or looked up — they would collect a rating nobody can
        // see, under a Google first name they never chose to show. The client dims the button
        // for this, but the rule belongs here too: a build already in someone's hands is beyond
        // our reach, and this is the only place that cannot be bypassed.
        var username = await users.GetUsernameAsync(userId.Value, Context.ConnectionAborted);

        if (string.IsNullOrWhiteSpace(username))
        {
            logger.LogInformation("Queue refused for {Email}: no username", email);
            return new QueueStatus("no_username", 0, matchmaking.QueueLength);
        }

        var displayName = await OpponentFacingNameAsync(userId.Value);

        // Read here, once, because pairing cannot go to the database -- see MatchPlayer.Avoid.
        var avoid = await blocks.AvoidSetAsync(userId.Value, Context.ConnectionAborted);

        var player = new MatchPlayer(userId.Value, email, Context.ConnectionId, displayName)
        {
            Avoid = avoid
        };

        var result = matchmaking.Join(player);

        if (result.Outcome == JoinQueueOutcome.AlreadyInMatch && result.Match is not null)
            return new QueueStatus("in_match", 0, matchmaking.QueueLength);

        if (result.Match is null)
        {
            // Only a new place in the queue: "queued again" is a dropped connection come back.
            if (result.Outcome == JoinQueueOutcome.Queued) adminAlerts.PlayerQueued(userId.Value, username);

            return new QueueStatus("queued", result.Position, matchmaking.QueueLength);
        }

        await starter.StartAsync(result.Match, Context.ConnectionAborted);
        return new QueueStatus("matched", 0, matchmaking.QueueLength);
    }

    public QueueStatus LeaveQueue()
    {
        var userId = Context.User?.GetUserId();
        if (userId is null) throw new HubException("Kimlik cozulemedi");

        bool removed = matchmaking.Leave(userId.Value);
        return new QueueStatus(removed ? "left" : "not_queued", 0, matchmaking.QueueLength);
    }

    /// <summary>
    /// The name the other player will see. The username the player chose themselves comes
    /// first: they picked it knowing it would be shown, which is not true of the name on their
    /// Google account. That one stays as the fallback for accounts from before names existed
    /// and is still reduced to its first word, never the surname.
    ///
    /// Either way it goes through DisplayNames, because the client draws with legacy UI.Text
    /// and will not arrange Arabic or Hebrew itself — and a username may be in any script.
    /// </summary>
    private async Task<string> OpponentFacingNameAsync(Guid userId)
    {
        var username = await users.GetUsernameAsync(userId, Context.ConnectionAborted);

        if (!string.IsNullOrWhiteSpace(username)) return DisplayNames.ForDisplay(username);

        return DisplayNames.ForOpponent(Context.User?.FindFirst("name")?.Value);
    }

    private Task BroadcastOnlineCount() =>
        Clients.All.SendAsync("OnlineCount", onlineTracker.Count);

    /// <summary>
    /// Tells this player's friends that they have come online or gone off it, so a friend list
    /// or a profile left open stops saying the opposite. The count above is not enough on its
    /// own: it says how many are here, never which.
    ///
    /// To friends only. Presence says where a person is and when, which is more about their day
    /// than a card game needs to hand out -- a friend list is a list the player agreed to, and
    /// everyone on it can already see this by opening the screen.
    ///
    /// It carries an id and no state. The screens redraw by re-reading the profile or the list,
    /// which is fresher than anything this could carry and also answers the other question they
    /// ask -- whether the two are still friends -- so a state here would be a second copy of the
    /// truth. The id is only so a profile can tell whether the change is about the player it is
    /// showing, rather than fetching again every time any friend picks up their phone.
    /// </summary>
    private async Task BroadcastPresence(Guid userId)
    {
        // CancellationToken.None deliberately: on the disconnect path Context.ConnectionAborted
        // has already fired, and passing it would abandon this query exactly when it is needed.
        var friendIds = await friends.AcceptedFriendIdsAsync(userId, CancellationToken.None);

        if (friendIds.Length > 0)
            await Clients
                .Users(friendIds.Select(id => id.ToString()).ToArray())
                .SendAsync("PresenceChanged", userId.ToString());

        // And whoever else has their profile open. Friends are left out: the line above has
        // already told them, and their profile would be read twice. No id for these -- a
        // non-friend is never given one -- and none is needed: the screen it is about is the
        // one they have open.
        var watchers = profileWatchers.WatchersOf(userId).Except(friendIds).ToArray();

        if (watchers.Length > 0)
            await Clients
                .Users(watchers.Select(id => id.ToString()).ToArray())
                .SendAsync("WatchedPresenceChanged");
    }
}
