using System.Net;
using System.Text.Json;
using FYI.Controllers;
using FYI.Managers.Database;
using GYI.src.dataModels;
using Npgsql;

namespace FYI.IntegrationTests;

/// <summary>
/// Editorial approval, rejection, and removal through the HTTP API and PostgreSQL state transitions.
/// </summary>
[TestClass]
public sealed class EconomicReviewTests : ApiTest
{
    /// <summary>
    /// Checks that approving a pending proposal exposes its public variant and records the editor and review
    /// time.
    /// </summary>
    [TestMethod]
    public async Task ApprovalPublishesTheVariantAndRecordsTheReviewer()
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var proposal = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1]));
        await ExpectAsync(economicOperator, HttpMethod.Put, Inbox + "/settings", HttpStatusCode.NoContent,
            new NotificationSettingsInput(false));
        var actor = await GetAsync<Identity>(editor, Session);
        await ReviewAsync(editor, id, proposal);

        var detail = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}");
        Assert.AreEqual(proposal, detail.Variants.Single().Id);
        var review = (await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id))).Single();
        Assert.AreEqual("approved", review.Status);
        Assert.AreEqual(1, review.Revision);
        Assert.IsNull(review.RejectionReason);
        Assert.IsTrue(await ScalarAsync<bool>("""
            SELECT reviewed_by = @actor AND reviewed_at IS NOT NULL
            FROM fyi.economic_stop_proposal WHERE id = @proposal
            """, ("actor", actor.Id), ("proposal", proposal)));
        var notice = (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications.Single();
        Assert.AreEqual(proposal, notice.ProposalId);
        Assert.AreEqual("approved", notice.Outcome);
        Assert.AreEqual(id, notice.ItineraryId);
        Assert.AreEqual(Editorial.Title, notice.ItineraryTitle);
        Assert.AreEqual("Tappa 1", notice.DepartureName);
        Assert.AreEqual("Tappa 2", notice.ArrivalName);
        Assert.IsNull(notice.RejectionReason);
        Assert.IsFalse(notice.Read);
        var history = await GetAsync<EconomicStopProposalHistoryEntry[]>(economicOperator,
            $"{Proposals}/mine/{notice.ProposalId}/history");
        Assert.AreEqual("approved", history[0].Status);
    }

    /// <summary>
    /// Verifies reason validation for rejected proposals and checks that failed requests leave pending state
    /// and an empty inbox.
    /// </summary>
    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow(" \t")]
    [DataRow("Rifiuto\0invalido")]
    public async Task RejectingAProposalRequiresAValidReason(string? reason)
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var proposal = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1]));
        var problem = await SendAsync<JsonElement>(editor, HttpMethod.Put, ReviewPath(id, proposal),
            new ReviewEconomicStop(false, reason), HttpStatusCode.BadRequest);

        HasError(problem, "reason");
        Assert.AreEqual("pending", (await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id))).Single().Status);
        Assert.HasCount(0, (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications);
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.economic_stop_proposal_history"));
    }

    /// <summary>
    /// Turns off opportunity notices before rejecting a proposal to verify separate moderation delivery,
    /// trimmed reasons, and retry behavior.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RejectionSendsTheReasonEvenWithOpportunityNotificationsDisabled(bool closeBeforeReview)
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var proposal = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1]));
        await ExpectAsync(economicOperator, HttpMethod.Put, Inbox + "/settings", HttpStatusCode.NoContent,
            new NotificationSettingsInput(false));
        if (closeBeforeReview) await SetParticipationAsync(editor, id, false);

        await ReviewAsync(editor, id, proposal, approve: false, reason: "  Orari incompatibili  ");
        var inbox = await GetAsync<OperatorInbox>(economicOperator, Inbox);
        Assert.IsFalse(inbox.NotificationsEnabled);
        var notice = inbox.Notifications.Single();
        Assert.AreEqual(proposal, notice.ProposalId);
        Assert.AreEqual("rejected", notice.Outcome);
        Assert.AreEqual("Tappa 1", notice.DepartureName);
        Assert.AreEqual("Tappa 2", notice.ArrivalName);
        Assert.AreEqual(id, notice.ItineraryId);
        Assert.AreEqual("Degustazione", notice.ProposalName);
        Assert.AreEqual("Orari incompatibili", notice.RejectionReason);
        Assert.AreEqual(!closeBeforeReview, notice.Open);
        Assert.IsFalse(notice.Read);
        Assert.HasCount(0, notice.MatchingCaps);

        var reviewed = (await GetAsync<EconomicStopProposal[]>(economicOperator, Proposals + "/mine")).Single();
        Assert.AreEqual("rejected", reviewed.Status);
        Assert.AreEqual(notice.RejectionReason, reviewed.RejectionReason);
        Assert.HasCount(0, (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).Variants);
        await ExpectAsync(editor, HttpMethod.Put, ReviewPath(id, proposal), HttpStatusCode.Conflict,
            new ReviewEconomicStop(false, "Motivo duplicato"));
        var afterRetry = (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications.Single();
        Assert.AreEqual(notice.Id, afterRetry.Id);
        Assert.AreEqual(notice.RejectionReason, afterRetry.RejectionReason);
    }

    /// <summary>
    /// Exercises the ownership check for each moderation action using the other authenticated editor.
    /// </summary>
    [TestMethod]
    [DataRow("list")]
    [DataRow("approve")]
    [DataRow("reject")]
    [DataRow("remove")]
    public async Task OnlyTheItineraryOwnerCanReviewOrRemoveItsProposals(string action)
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var other = await LoginAsync("editor2");
        var proposal = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1]));
        switch (action)
        {
            case "list":
                await ExpectAsync(other, HttpMethod.Get, ReviewPath(id), HttpStatusCode.NotFound);
                break;
            case "remove":
                await ReviewAsync(editor, id, proposal);
                await ExpectAsync(other, HttpMethod.Delete, ReviewPath(id, proposal), HttpStatusCode.NotFound);
                break;
            default:
                await ExpectAsync(other, HttpMethod.Put, ReviewPath(id, proposal), HttpStatusCode.NotFound,
                    new ReviewEconomicStop(action == "approve", "Proposta non pertinente"));
                break;
        }

        var item = (await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id))).Single();
        Assert.AreEqual(action == "remove" ? "approved" : "pending", item.Status);
        Assert.HasCount(action == "remove" ? 1 : 0,
            (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications);
    }

    /// <summary>
    /// Uses an itinerary owned by the same editor to verify that the proposal must also belong to the
    /// requested route.
    /// </summary>
    [TestMethod]
    public async Task AProposalCannotBeReviewedViaAnotherItineraryOfTheSameEditor()
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var other = await CreateItineraryAsync(editor, stops, open: true, publish: true, title: "Altro percorso");
        var proposal = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1]));

        await ExpectAsync(editor, HttpMethod.Put, ReviewPath(other, proposal), HttpStatusCode.Conflict,
            new ReviewEconomicStop(true, null));
        await ReviewAsync(editor, id, proposal);
        await ExpectAsync(editor, HttpMethod.Delete, ReviewPath(other, proposal), HttpStatusCode.NotFound);
        Assert.AreEqual(proposal, (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).Variants.Single().Id);
        Assert.HasCount(0, await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(other)));
    }

    /// <summary>
    /// Closes participation around a pending proposal and verifies that the editor can approve it once the
    /// itinerary reopens.
    /// </summary>
    [TestMethod]
    public async Task ClosingParticipationBlocksNewApprovalsUntilItReopens()
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var proposal = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1]));
        await SetParticipationAsync(editor, id, false);
        await ExpectAsync(editor, HttpMethod.Put, ReviewPath(id, proposal), HttpStatusCode.Conflict,
            new ReviewEconomicStop(true, null));
        Assert.AreEqual("pending", (await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id))).Single().Status);
        Assert.HasCount(0, (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).Variants);

        await SetParticipationAsync(editor, id, true);
        await ReviewAsync(editor, id, proposal);
        Assert.AreEqual(proposal, (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).Variants.Single().Id);
    }

    /// <summary>
    /// Removes one of two approved experiences and checks its archived states, the surviving choice, and the
    /// unchanged fixed route.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RemovingOneApprovedVariantPreservesTheOtherVariants(bool closeBeforeRemoving)
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var keep = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1], "Museo"));
        var remove = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1], "Cantina"));
        await ReviewAsync(editor, id, keep);
        await ReviewAsync(editor, id, remove);
        if (closeBeforeRemoving) await SetParticipationAsync(editor, id, false);
        var detailBefore = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}");
        CollectionAssert.AreEquivalent(new[] { keep, remove }, detailBefore.Variants.Select(stop => stop.Id).ToArray());

        await ExpectAsync(editor, HttpMethod.Delete, ReviewPath(id, remove), HttpStatusCode.NoContent);
        await ExpectAsync(editor, HttpMethod.Delete, ReviewPath(id, remove), HttpStatusCode.NoContent);
        await ExpectAsync(economicOperator, HttpMethod.Delete, $"{Proposals}/mine/{remove}", HttpStatusCode.Conflict);

        var detail = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}");
        Assert.AreEqual(keep, detail.Variants.Single().Id);
        CollectionAssert.AreEqual(stops, detail.Stops.Select(stop => stop.Id).ToArray());
        var list = await GetAsync<EconomicStopProposal[]>(economicOperator, Proposals + "/mine");
        Assert.AreEqual("removed", list.Single(item => item.Stop.Id == remove).Status);
        var history = await GetAsync<EconomicStopProposalHistoryEntry[]>(economicOperator,
            $"{Proposals}/mine/{remove}/history");
        CollectionAssert.AreEqual(new[] { "removed", "approved", "pending" }, history.Select(entry => entry.Status).ToArray());
    }

    /// <summary>
    /// Attempts to remove a pending proposal and checks that it remains awaiting a review decision.
    /// </summary>
    [TestMethod]
    public async Task RemovingAPendingProposalDoesNotReplaceEditorialReview()
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var proposal = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1]));
        await ExpectAsync(editor, HttpMethod.Delete, ReviewPath(id, proposal), HttpStatusCode.NotFound);
        Assert.AreEqual("pending", (await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id))).Single().Status);
    }

    /// <summary>A failed inbox insert must leave both the pending revision and its history intact.</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task FailedNotificationRollsBackReviewAndAllowsRetry(bool approve)
    {
        var (editor, actor, id, stops) = await CreateOpenRouteAsync();
        var proposal = await SubmitAsync(actor, Experience(id, stops[0], stops[1]));
        var owner = await ScalarAsync<Guid>("SELECT created_by FROM fyi.itinerary WHERE id = @id", ("id", id));
        var reason = approve ? null : "Cambia orario";
        var store = new EconomicStopsService(IntegrationSuite.Environment.Database);

        // Simulate an unavailable inbox in the disposable test database, after the decision has been written.
        await ExecuteAsync("""
            ALTER TABLE fyi.itinerary_notification ADD CONSTRAINT test_block_delivery CHECK (proposal_id IS NULL)
            """);
        try
        {
            var error = await Assert.ThrowsExactlyAsync<PostgresException>(() =>
                store.ReviewAsync(owner, id, proposal, 1, approve, reason, CancellationToken.None));
            Assert.AreEqual("test_block_delivery", error.ConstraintName);
        }
        finally
        {
            await ExecuteAsync("ALTER TABLE fyi.itinerary_notification DROP CONSTRAINT test_block_delivery");
        }

        var historyPath = $"{Proposals}/mine/{proposal}/history";
        var pending = (await GetAsync<EconomicStopProposalHistoryEntry[]>(actor, historyPath)).Single();
        Assert.AreEqual("pending", pending.Status);
        Assert.IsNull(pending.RejectionReason);
        Assert.HasCount(0, (await GetAsync<OperatorInbox>(actor, Inbox)).Notifications);
        Assert.HasCount(0, (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).Variants);

        await ReviewAsync(editor, id, proposal, approve, reason, revision: 1);
        var notice = (await GetAsync<OperatorInbox>(actor, Inbox)).Notifications.Single();
        Assert.AreEqual(approve ? "approved" : "rejected", notice.Outcome);
        Assert.AreEqual(reason, notice.RejectionReason);
        Assert.HasCount(2, await GetAsync<EconomicStopProposalHistoryEntry[]>(actor, historyPath));
    }

    /// <summary>
    /// Races identical decisions for one revision and verifies a single matching inbox notice.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ConcurrentReviewsCommitOnlyOneDecisionAndOneNotification(bool approve)
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var proposal = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1]));
        var review = ReviewPath(id, proposal);
        var decision = new ReviewEconomicStop(approve, approve ? null : "Orari incompatibili");
        var firstWrite = RequestAsync(editor, HttpMethod.Put, review, decision);
        var secondWrite = RequestAsync(editor, HttpMethod.Put, review, decision);
        using var first = await firstWrite;
        using var second = await secondWrite;
        CollectionAssert.AreEquivalent(new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict },
            new[] { first.StatusCode, second.StatusCode });

        var outcome = approve ? "approved" : "rejected";
        var item = (await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id))).Single();
        Assert.AreEqual(outcome, item.Status);
        var notice = (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications.Single();
        Assert.AreEqual(outcome, notice.Outcome);
        Assert.AreEqual(decision.Reason, notice.RejectionReason);
        var history = await GetAsync<EconomicStopProposalHistoryEntry[]>(economicOperator,
            $"{Proposals}/mine/{proposal}/history");
        CollectionAssert.AreEqual(new[] { outcome, "pending" }, history.Select(entry => entry.Status).ToArray());
    }

    /// <summary>A decision captures the reviewed revision, while operator actions leave the inbox unchanged.</summary>
    [TestMethod]
    public async Task RevisingAndWithdrawingDoNotNotifyAndLaterReviewsPreserveTheEarlierMessage()
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1]);
        var proposal = await SubmitAsync(economicOperator, input);
        await ReviewAsync(editor, id, proposal);
        var first = (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications.Single();

        var changes = input with { Name = "Nuova visita", DepartureStopId = stops[1], ArrivalStopId = stops[2], Revision = 1 };
        await ExpectAsync(economicOperator, HttpMethod.Put, $"{Proposals}/mine/{proposal}", HttpStatusCode.NoContent, changes);
        Assert.AreEqual(first.Id, (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications.Single().Id);
        await ReviewAsync(editor, id, proposal, approve: false, reason: "Tratto sovrapposto", revision: 2);
        await ExpectAsync(economicOperator, HttpMethod.Delete, $"{Proposals}/mine/{proposal}", HttpStatusCode.NoContent);

        var notices = (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications;
        Assert.HasCount(2, notices);
        var approved = notices.Single(notice => notice.Id == first.Id);
        Assert.AreEqual("approved", approved.Outcome);
        Assert.AreEqual(input.Name, approved.ProposalName);
        Assert.AreEqual("Tappa 1", approved.DepartureName);
        Assert.AreEqual("Tappa 2", approved.ArrivalName);
        Assert.IsNull(approved.RejectionReason);
        var rejected = notices.Single(notice => notice.Id != first.Id);
        Assert.AreEqual("rejected", rejected.Outcome);
        Assert.AreEqual(proposal, rejected.ProposalId);
        Assert.AreEqual("Tappa 2", rejected.DepartureName);
        Assert.AreEqual("Tappa 3", rejected.ArrivalName);
        Assert.AreEqual("Tratto sovrapposto", rejected.RejectionReason);
    }

    /// <summary>Another operator's decision can neither appear in the inbox nor expose its notice or proposal.</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task DecisionNotificationsArePrivateToTheProposalOwner(bool approve)
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var otherOperator = await LoginAsync("economicoperator2");
        var first = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1], "Prima visita"));
        var proposal = await SubmitAsync(otherOperator, Experience(id, stops[0], stops[1], "Seconda visita"));
        Assert.AreEqual(first, (await GetAsync<EconomicStopProposal[]>(economicOperator, Proposals + "/mine")).Single().Stop.Id);
        Assert.AreEqual(proposal, (await GetAsync<EconomicStopProposal[]>(otherOperator, Proposals + "/mine")).Single().Stop.Id);
        var proposals = await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id));
        Assert.AreEqual("Operatore Demo", proposals.Single(item => item.Stop.Id == first).OperatorName);
        Assert.AreEqual("Operatore Demo 2", proposals.Single(item => item.Stop.Id == proposal).OperatorName);
        await ReviewAsync(editor, id, proposal, approve, approve ? null : "Orari incompatibili");

        var notice = (await GetAsync<OperatorInbox>(otherOperator, Inbox)).Notifications.Single();
        Assert.AreEqual(proposal, notice.ProposalId);
        Assert.HasCount(0, (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications);
        await ExpectAsync(economicOperator, HttpMethod.Put, $"{Inbox}/{notice.Id}/read", HttpStatusCode.NotFound);
        await ExpectAsync(economicOperator, HttpMethod.Get, $"{Proposals}/mine/{proposal}/history", HttpStatusCode.NotFound);
    }
}
