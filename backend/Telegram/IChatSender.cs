namespace TeamleadsBackend.Telegram;

// The one thing the outbox needs from Telegram: put this text in that chat, tell me
// whether it landed and what message id it got.
//
// This exists so the delivery loop does not name a Bot API library. Which client is
// underneath – the hand-rolled TelegramClient, a package, something else later – is an
// adapter concern, and swapping it must not touch Outbox or its tests. Before this port
// existed, a PR replacing the client broke the test project's compile, because the
// vendor type WAS the seam.
//
// Six methods, not the Bot API. Each one is here because a feature moved onto it:
// sendMessage for the outbox, editMessageText for the moderation card, sendPoll for the
// weekly dilemma, answerCallbackQuery for the spinner on an admin's button, stopPoll for
// the dilemma reveal's tally, and getFile plus the download behind it for the voice
// message /paste turns into a transcript.
//
// Two calls are deliberately NOT here, and still go through TelegramClient directly:
//
//   answerInlineQuery    – archive search from the inline strip.
//   getChatMember        – "is this DM user in one of the voice chats?"
//
// Bucketlab.Telebot 0.0.75 has no method for either, so putting them on the port would only buy
// an adapter that throws. It moves the day the package grows it; nothing above the port
// has to change when it does. That is not a hypothetical promise: stopPoll was the second
// such exception until 0.0.75 grew it and DilemmaService dropped its concrete client, and
// a threaded reply was a third under 0.0.7 – the package could only express it through an
// object it filled with nulls, which stopped in 0.0.72 and is what ReplyToMessageId below
// is doing back on the port.
public interface IChatSender
{
    Task<SendOutcome> SendMessageAsync(ChatMessage message, CancellationToken ct);

    Task<SendOutcome> EditMessageTextAsync(ChatEdit edit, CancellationToken ct);

    Task<SendOutcome> SendPollAsync(ChatPoll poll, CancellationToken ct);

    Task<SendOutcome> AnswerCallbackAsync(CallbackAnswer answer, CancellationToken ct);

    Task<PollOutcome> StopPollAsync(ChatPollStop stop, CancellationToken ct);

    Task<FileOutcome> DownloadFileAsync(string fileId, CancellationToken ct);
}

// A downloaded file, whole, in memory. Voice messages are the only files this bot reads,
// and Telegram caps what a bot may download at 20 MB, so a buffer is the honest shape –
// the next stop is an HTTP upload that wants the bytes anyway.
public readonly record struct FileOutcome(bool Ok, byte[]? Content, string? Error)
{
    public static FileOutcome Downloaded(byte[] content) => new(true, content, null);

    public static FileOutcome Failed(string error) => new(false, null, error);
}

// What to send, in our vocabulary rather than any library's.
//
// ReplyMarkupJson stays a JSON string on purpose. The outbox serializes the keyboard at
// enqueue time and stores it in a column, so JSON is already the wire format between
// "decided to send" and "sent"; handing the adapter that string lets each one
// deserialize into whatever shape its client wants, and keeps a vendor keyboard type
// out of both the queue and the port.
//
// It is also the whole keyboard model: any button kind the Bot API has – callback_data, url,
// web_app – is expressible, and an adapter must put it on the wire as given. A client whose
// own button type cannot hold a kind (Telebot 0.0.75 has no web_app) passes the JSON through
// instead of round-tripping it; see TelebotChatSender.RawMarkup.
//
// DisablePreview is explicit, not assumed. A moderation card is mostly links, and with
// previews on it renders as a wall of cards instead of one message. Any adapter that
// cannot honour this is changing behaviour, and the contract test says so out loud.
//
// ReplyToMessageId threads the answer under the message it is about – /paste in the
// community chat puts the link under the wall of text it replaces, and the bot's "I can't
// read that file" answer names the file it means. An adapter must also allow the reply
// target to be missing: the original may already be deleted, and a lost reply target must
// never turn into a lost answer.
//
// ParseMode is null (plain text) for almost everything: user content goes out as is and can never
// break formatting. A message the bot composes itself may use "HTML" – it must then escape every
// value it inserts (/challenge does, so the token sits in <code> and copies with one tap).
public sealed record ChatMessage(
    long ChatId,
    string Text,
    string? ReplyMarkupJson = null,
    bool DisablePreview = true,
    long? ReplyToMessageId = null,
    string? ParseMode = null);

// Rewriting a message already in a chat. This is how the moderation card settles: the
// buttons come off and the card says what was decided, in place, rather than the admin
// chat filling with a running commentary.
//
// A null keyboard means "no buttons", not "leave the buttons alone" – a decided card
// must not offer a second tap.
public sealed record ChatEdit(
    long ChatId,
    long MessageId,
    string Text,
    string? ReplyMarkupJson = null);

// An anonymous, non-quiz poll: the only kind this bot posts.
//
// No correct answer, by construction rather than by convention – a dilemma has none, and
// a client that turned this into a quiz would have Telegram announce a winner the
// scenario never picked. Anonymity is the reason the format works at all: a vote costs
// nothing and names nobody, so people who never type in a chat full of their colleagues
// still take part.
public sealed record ChatPoll(
    long ChatId,
    string Question,
    IReadOnlyList<string> Options);

// The answer to a tapped inline button. Fire-and-forget by nature: by the time this goes
// out the decision is already recorded, and all it does is stop the spinner. Text is
// optional – some taps have nothing to say beyond "heard you".
public sealed record CallbackAnswer(
    string CallbackQueryId,
    string? Text = null);

// Closing a poll that is already in a chat, to read its final tally. Named like the poll
// it closes rather than the poll it creates, because the two carry different facts: a
// ChatPoll says what to ask, a ChatPollStop says which posted message to end.
public sealed record ChatPollStop(
    long ChatId,
    long MessageId);

// A stopPoll attempt's outcome. A result rather than an exception for the same reason as
// SendOutcome – a poll someone closed by hand or a message someone deleted is an expected
// condition, not a crash – but a separate type, because what it carries is different:
// there is no message id to report and no migration to act on (the caller is the reveal,
// which repoints nothing), only the tally or the reason it is missing.
public readonly record struct PollOutcome(bool Ok, int[]? Votes, string? Error)
{
    public static PollOutcome Closed(int[] votes) => new(true, votes, null);

    // Error is non-null by construction, same as SendOutcome.Failed.
    public static PollOutcome Failed(string error) => new(false, null, error);
}

// A delivery attempt's outcome. A result rather than an exception, because a Telegram
// outage, a rate limit or a bot kicked from the chat are all expected conditions here –
// the outbox turns them into a retry, not a 500. Adapters wrapping a client that throws
// are responsible for translating; see BotApiChatSender.
public readonly record struct SendOutcome(bool Ok, long MessageId, string? Error, long? MigrateToChatId = null)
{
    public static SendOutcome Delivered(long messageId) => new(true, messageId, null);

    // Error is non-null by construction: a failure with no reason is undebuggable, and
    // this string is what lands in OutboxMessage.LastError.
    public static SendOutcome Failed(string error) => new(false, 0, error);

    // A failure that carries its own fix: the chat still exists, it just has a new id.
    //
    // Telegram assigns a new id when a group is upgraded to a supergroup, and answers
    // every send to the old one with `parameters.migrate_to_chat_id`. Retrying the old id
    // can only fail again, so an adapter that flattens this into a plain Failed burns the
    // whole backoff ladder and loses the message – which is exactly what happened to
    // outbox 6 (an anon moderation card) the day the admin group was upgraded.
    //
    // Modelled as its own outcome rather than a magic string in Error: the delivery loop
    // has to ACT on it (repoint the destination, retry now), and parsing English out of
    // an error message to decide that is not a contract.
    public static SendOutcome Migrated(long newChatId, string error) => new(false, 0, error, newChatId);
}
