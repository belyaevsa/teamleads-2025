using System.Text.Json;
using Telebot;
using Telebot.Models;

namespace TeamleadsBackend.Telegram;

// IChatSender over Bucketlab.Telebot 0.0.75 – the client in use today.
//
// Everything that makes this package different from the hand-rolled client is contained
// here: it signals failure by throwing, it has no typed ResponseParameters, and its
// message ids are 32-bit. Nothing above the port learns any of that.
//
// How the coverage grew: 0.0.6 could do sendMessage alone, which is why every other call
// stayed on TelegramClient. 0.0.7 added editMessageText and answerCallbackQuery, taking the
// moderation card and the button spinner, with sendPoll alongside them. 0.0.72 stopped
// serializing unset members as explicit nulls, which is what made a threaded reply safe to
// send – under 0.0.7 reply_parameters went out with seven nulls in it and Telegram refuses
// a request holding one. 0.0.75 grew stopPoll, taking the dilemma reveal's tally off
// TelegramClient. getFile and DownloadFileAsync arrived in the same 0.0.75 and sat unused
// until /paste learned to transcribe voice messages. What is still out of reach:
// answerInlineQuery and getChatMember, which the package has no method for at all. See
// IChatSender.
public sealed class TelebotChatSender(ITelegramClient client) : IChatSender
{
    public Task<SendOutcome> SendMessageAsync(ChatMessage message, CancellationToken ct) =>
        CallAsync(async () =>
        {
            var sent = await client.SendMessageAsync(
                new SendMessageRequestParams(
                    message.ChatId, message.Text,
                    ParseMode: message.ParseMode,
                    LinkPreviewOptions: PreviewOptions(message.DisablePreview),
                    ReplyParameters: ReplyTo(message.ReplyToMessageId),
                    ReplyMarkup: RawMarkup.Of(message.ReplyMarkupJson)),
                ct);
            return SendOutcome.Delivered(sent.MessageId);
        }, SendFailed, ct);

    public Task<SendOutcome> EditMessageTextAsync(ChatEdit edit, CancellationToken ct) =>
        CallAsync(async () =>
        {
            // Message ids are int here and long everywhere else. Telegram's own ids are
            // well inside int range, and a card whose id somehow is not is a card we
            // could not have sent in the first place.
            var edited = await client.EditMessageTextAsync(
                new EditMessageTextRequestParams(
                    edit.ChatId, checked((int)edit.MessageId), edit.Text,
                    ParseMode: null,
                    LinkPreviewOptions: PreviewOptions(true),
                    ReplyMarkup: Markup(edit.ReplyMarkupJson)),
                ct);
            return SendOutcome.Delivered(edited.MessageId);
        }, SendFailed, ct);

    // Telebot's sendPoll takes the chat, the question and the options and nothing else.
    // That is exactly the poll this bot posts: is_anonymous and type default to `true`
    // and `regular` at Telegram's end, which is what the dilemma asked for explicitly
    // before. See ChatPoll – no quiz, no correct answer, by construction.
    public Task<SendOutcome> SendPollAsync(ChatPoll poll, CancellationToken ct) =>
        CallAsync(async () =>
        {
            var sent = await client.SendPollAsync(
                new SendPollRequestParams(
                    poll.ChatId, poll.Question,
                    poll.Options.Select(o => new InputPollOption(o)).ToList()),
                ct);
            return SendOutcome.Delivered(sent.MessageId);
        }, SendFailed, ct);

    // Returns `true`, not a message – there is nothing to carry a message id, and the
    // port's MessageId stays 0 the way it does for the hand-rolled client.
    public Task<SendOutcome> AnswerCallbackAsync(CallbackAnswer answer, CancellationToken ct) =>
        CallAsync(async () =>
        {
            // The three optional members are left unset: since 0.0.72 an unset member is
            // an absent field rather than a null one, so Telegram simply gets its own
            // defaults. A tap with nothing to say sends no text at all – the spinner stops
            // and no toast is shown.
            await client.AnswerCallbackQueryAsync(
                new AnswerCallbackQueryRequestParams(answer.CallbackQueryId, answer.Text,
                    ShowAlert: null, Url: null, CacheTime: null),
                ct);
            return SendOutcome.Delivered(0);
        }, SendFailed, ct);

    // The call that kept DilemmaService on the concrete client until 0.0.75 grew this
    // method. The tally comes back as Poll.Options in option order, which is the exact
    // shape the reveal zips against the scenario's options.
    public Task<PollOutcome> StopPollAsync(ChatPollStop stop, CancellationToken ct) =>
        CallAsync(async () =>
        {
            var poll = await client.StopPollAsync(
                new StopPollRequestParams(stop.ChatId, checked((int)stop.MessageId)), ct);
            return PollOutcome.Closed([.. poll.Options.Select(o => o.VoterCount)]);
        }, PollOutcome.Failed, ct);

    // Two calls: getFile resolves the id to a path on Telegram's file server, the download
    // fetches it. Through the same transport as everything else, so the same 15-second
    // timeout – a 20 MB file (Telegram's cap for bots) comes off their CDN well inside it.
    public Task<FileOutcome> DownloadFileAsync(string fileId, CancellationToken ct) =>
        CallAsync(async () =>
        {
            var file = await client.GetFileAsync(new GetFileRequestParams(fileId), ct);
            await using var stream = await client.DownloadFileAsync(file, ct);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            return FileOutcome.Downloaded(buffer.ToArray());
        }, FileOutcome.Failed, ct);

    // The one place that turns "this client throws" into "the port returns an outcome".
    // Every method funnels through it so a new one cannot forget to. What a failure looks
    // like is the method's own business – a send distinguishes a migration, a poll stop
    // does not – so the failure shape travels with the call.
    private static async Task<T> CallAsync<T>(Func<Task<T>> call, Func<string, T> failed, CancellationToken ct)
    {
        try
        {
            return await call();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Only a genuine shutdown propagates. The `when` clause matters: HttpClient
            // reports its own timeout as TaskCanceledException, which derives from
            // OperationCanceledException, so filtering on the type alone would let a slow
            // Telegram escape into DispatchDueAsync and discard the whole batch. Checking
            // the caller's token is what separates "we are stopping" from "it was slow".
            throw;
        }
        catch (Exception ex)
        {
            // Telebot signals every failure by throwing – protocol errors, HTTP status
            // codes, deserialization problems. The port promises an outcome, so they all
            // become one here.
            return failed(ex.Message);
        }
    }

    // SendOutcome's failure shape, apart from the shared core because a send can be told
    // to migrate and a poll stop cannot.
    private static SendOutcome SendFailed(string message) =>
        MigrateToChatIdOf(message) is { } newChatId
            ? SendOutcome.Migrated(newChatId, message)
            : SendOutcome.Failed(message);

    // editMessageText takes the package's own InlineKeyboardMarkup and nothing else, so an
    // edit's keyboard still round-trips through it – which keeps text, url and callback_data
    // and drops any other button kind. Every keyboard this bot edits is callback buttons.
    private static InlineKeyboardMarkup? Markup(string? json) =>
        json is null ? null : JsonSerializer.Deserialize<InlineKeyboardMarkup>(json);

    // sendMessage takes the IReplyMarkup interface, and that is the way past the package's
    // button model. Telebot 0.0.75's InlineKeyboardButton knows text, url and callback_data
    // only, so a web_app button (/itogi's «Открыть мой 2026») deserialized into it came out
    // as a bare text button, which Telegram refuses in an inline keyboard. The port already
    // carries the keyboard as JSON – see ChatMessage – so it goes on the wire as written,
    // whatever button kinds it holds. Pinned by ChatSenderContractTests for both adapters.
    private sealed class RawMarkup(string json) : IReplyMarkup
    {
        public static RawMarkup? Of(string? json) => json is null ? null : new RawMarkup(json);

        public string ToJson() => json;
    }

    // AllowSendingWithoutReply is not optional politeness: the message being replied to may
    // already be deleted, and without it Telegram refuses the send outright – a lost reply
    // target turning into a lost answer.
    //
    // Everything else stays unset. That is only safe from 0.0.72 on; before it, the six
    // unset members went out as explicit nulls and Telegram rejected the whole call, and
    // there is no value for `quote` that would have been a no-op. Hence the sweep in
    // TelebotChatSenderContractTests, which fails the day a version regresses on this.
    private static ReplyParameters? ReplyTo(long? messageId) =>
        messageId is null
            ? null
            : new ReplyParameters(
                MessageId: checked((int)messageId.Value),
                ChatId: null,
                EphemeralMessageId: null,
                AllowSendingWithoutReply: true,
                Quote: null,
                QuoteParseMode: null,
                QuotePosition: null,
                ChecklistTaskId: null,
                PollOptionId: null);

    // Digs parameters.migrate_to_chat_id out of the exception text.
    //
    // Telebot's TelebotException carries only a status code and a message, and the message
    // is the raw response body behind an "HTTP error 400: " prefix – there is no typed
    // ResponseParameters to read. So the body gets parsed back out of the string here.
    //
    // This belongs in the adapter and nowhere else. It is precisely the kind of vendor
    // quirk the port exists to absorb: Outbox acts on SendOutcome.Migrated and never
    // learns that one of its clients communicates by throwing formatted English.
    private static long? MigrateToChatIdOf(string message)
    {
        var start = message.IndexOf('{');
        if (start < 0) return null;

        try
        {
            using var body = JsonDocument.Parse(message[start..]);
            return body.RootElement.TryGetProperty("parameters", out var parameters)
                && parameters.TryGetProperty("migrate_to_chat_id", out var id)
                && id.TryGetInt64(out var value)
                    ? value
                    : null;
        }
        catch (JsonException)
        {
            // The message was not a wrapped response body – a transport error, say.
            // Nothing to migrate to, so it stays an ordinary failure.
            return null;
        }
    }

    // Passing LinkPreviewOptions is what actually suppresses previews – reading the field
    // back in a test does not. Telebot only emits link_preview_options when this argument
    // is non-null, so leaving it off means previews stay on no matter what DisablePreview
    // says.
    //
    // The other four members stay unset, and that is the 0.0.72 upgrade paying for itself.
    // Through 0.0.71 they went out as `"url":null` and `"prefer_small_media":null`, Telegram
    // refused the whole call with `Bad Request: field "url" must be of type String`, and an
    // outbox message – a moderation card – burned through its retries and failed for good.
    // The workaround was to fill every member with a null-free stand-in; 0.0.72 omits unset
    // members instead, so the honest version is back.
    private static LinkPreviewOptions PreviewOptions(bool disabled) => new(
        IsDisabled: disabled,
        Url: null,
        PreferSmallMedia: null,
        PreferLargeMedia: null,
        ShowAboveText: null);
}
