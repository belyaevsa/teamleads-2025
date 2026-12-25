using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeamleadsBackend.Data;
using TeamleadsBackend.Challenges;
using TeamleadsBackend.Recaps;
using TeamleadsBackend.Search;
using TeamleadsBackend.Security;
using TeamleadsBackend.Settings;
using TeamleadsBackend.Telegram;
using TeamleadsBackend.Transcription;

namespace TeamleadsBackend.Endpoints;

// Telegram delivers updates here. Two jobs: accept anonymous questions sent to the
// bot in DM, and act on the moderation buttons in the admin chat.
//
// Deliberately NOT rate-limited: Telegram retries hard on any non-2xx, and a 429
// would make it back off on legitimate traffic. Access control is the unguessable
// path segment plus the secret-token header, both compared in constant time.
//
// Every path returns 200. A non-200 makes Telegram redeliver the same update
// forever, so failures are logged and swallowed rather than surfaced.
public static class TelegramWebhookEndpoints
{
    private const int MinTextLength = 20;

    private const string StartText = """
        Привет. Я Падаван – бот сообщества «Тимлид не кодит».

        Что я умею:
        🔍 Поиск по архиву: наберите @temlead_helper_bot и ключевое слово в любом чате.

        📋 Paste: длинный код, конфиг или лог превращаю в короткую ссылку.
           • здесь, в личке: /paste ваш код – или просто пришлите простыню длиннее 300 символов, я сам предложу;
           • прямо в общем чате: ответьте на чужую простыню командой /paste – ссылка встанет под ней, автором останется тот, кто ее написал.
           Paste не модерируется и рядом с ним видно имя автора – этим он и отличается от анонимного вопроса.

        🎙 Голосовые: ответьте на голосовое командой /paste – я расшифрую его, разложу по разделам и пришлю ссылку.
           • работает в чате сообщества, а в личке – для его участников; голосовые до 15 минут;
           • звук уходит на распознавание в OpenRouter и не сохраняется, хранится только текст с именем автора голосового.

        📚 Отчеты встреч: /access – попросить доступ к подробностям встреч (темы, мнения, выводы, запись). Только для участников чата: админ одобрит, и я пришлю одноразовую ссылку, доступ на 2 дня.

        🎄 Итоги 2026: /itogi – ваш год в чате сообщества; /itogi off – убрать себя из итогов.

        🧩 Челлендж для агентов: /challenge py или /challenge ts – PR, в котором спрятаны дефекты. Найдите их вместе со своим агентом.

        🎭 Анонимные вопросы: через меня можно задать вопрос в общий чат анонимно.

        Как работают анонимные вопросы:
        1. Пишете мне вопрос прямо сюда, одним сообщением.
        2. Админ проверяет его и публикует в чате от моего имени.
        3. Чат обсуждает. Кто прислал – не видит никто, включая админов.

        Что я храню: только текст. Ни вашего имени, ни id, ни username – в базе их нет.

        Не верите на слово – проверьте код, он открыт:
        github.com/belyaevsa/teamleads-2025/tree/master/backend
        """;

    public static IEndpointRouteBuilder MapTelegramWebhook(this IEndpointRouteBuilder api)
    {
        api.MapPost("/tg/webhook/{secret}", async (
            string secret,
            HttpRequest request,
            AnonService anon,
            DilemmaService dilemmas,
            QuestionService questions,
            SearchService search,
            VoicePasteService voice,
            RecapService recaps,
            ChallengeService challenges,
            TeamleadsBackend.Access.AccessService access,
            AppDbContext db,
            SettingsService settings,
            IChatSender chat,
            // The port covers every message this route sends. One call is left over:
            // inline query results, which the package behind IChatSender has no method for.
            // See IChatSender.
            TelegramClient tg,
            IOptions<TelegramOptions> options,
            IConfiguration cfg,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var log = loggerFactory.CreateLogger("Telegram.Webhook");
            var opt = options.Value;

            if (!opt.Enabled) return Results.NotFound();

            // Both gates: the path segment (leaks via logs/proxies) and the header
            // (never logged). Either one wrong => 404, not 401 – an unauthenticated
            // prober learns nothing about whether this route exists.
            var headerToken = request.Headers["X-Telegram-Bot-Api-Secret-Token"].ToString();
            if (!FixedTimeEquals(secret, opt.WebhookSecret!) || !FixedTimeEquals(headerToken, opt.WebhookSecret!))
            {
                log.LogWarning("Rejected webhook call with a bad secret.");
                return Results.NotFound();
            }

            Update? update;
            try
            {
                update = await JsonSerializer.DeserializeAsync<Update>(request.Body, JsonOpts, ct);
            }
            catch (JsonException ex)
            {
                log.LogWarning(ex, "Unparseable webhook payload.");
                return Results.Ok();
            }

            try
            {
                // Resolved per update rather than at startup: moving the moderation
                // group is a settings change, not a redeploy. 0 means "not configured",
                // and no real chat id is 0, so every admin path is simply inert.
                var adminChat = await settings.GetLongAsync("tg.admin_chat_id", ct);

                // One line per update saying what it was and what we did with it.
                // Deliberately never logs message text, telegram ids or usernames:
                // the anonymity promise has to hold in the log file too.
                if (update?.InlineQuery is { } inline) await HandleInlineQueryAsync(inline, search, tg, log, ct);
                else if (update?.CallbackQuery is { } cb) await HandleCallbackAsync(cb, anon, access, chat, adminChat, log, ct);
                else if (update?.Message is { } msg) await HandleMessageAsync(msg, anon, dilemmas, questions, search, voice, recaps, challenges, access, db, settings, chat, adminChat, cfg, log, ct);
                else log.LogInformation("Update ignored: no message, callback or inline_query (edit, poll answer or reaction).");
            }
            catch (Exception ex)
            {
                // Swallow: a 500 here means Telegram redelivers this update forever.
                log.LogError(ex, "Webhook handling failed.");
            }

            return Results.Ok();
        })
        .WithName("TelegramWebhook")
        .ExcludeFromDescription();

        return api;
    }

    // Every "say this in that chat" the webhook does, through the port.
    //
    // A named helper rather than a `new ChatMessage(...)` at each of the twenty call
    // sites: the defaults are the contract. Previews off unless a caller says otherwise
    // (a bot answer full of links must render as one message, not a stack of cards), and
    // no parse_mode anywhere – half of what this route echoes back is someone else's text,
    // and text that is interpreted as markup is text that can carry a hidden mention.
    private static Task<SendOutcome> SayAsync(
        IChatSender chat, long chatId, string text,
        long? replyToMessageId = null, bool disablePreview = true, CancellationToken ct = default) =>
        chat.SendMessageAsync(
            new ChatMessage(chatId, text, DisablePreview: disablePreview, ReplyToMessageId: replyToMessageId), ct);

    // ── messages ────────────────────────────────────────────────────────────

    private static async Task HandleMessageAsync(
        Message msg, AnonService anon, DilemmaService dilemmas, QuestionService questions, SearchService search,
        VoicePasteService voice, RecapService recaps, ChallengeService challenges,
        TeamleadsBackend.Access.AccessService access, AppDbContext db,
        SettingsService settings, IChatSender chat,
        long adminChat, IConfiguration cfg, ILogger log, CancellationToken ct)
    {
        // Commands are read from text OR caption, so "/paste" typed under a screenshot
        // works. `plainText` stays text-only: it feeds the anonymous-question path, and
        // publishing a caption without its attachment would strip half the meaning.
        var text = msg.Body?.Trim();
        var plainText = msg.Text?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            // A voice sent straight to the bot is almost always "please transcribe this".
            // Say how, rather than going quiet – in a DM only: in the community chat the
            // bot sees every voice, and answering each one would be noise.
            if (msg.Voice is not null && string.Equals(msg.Chat.Type, "private", StringComparison.Ordinal))
            {
                log.LogInformation("DM: bare voice message, explained /paste.");
                await SayAsync(chat, msg.Chat.Id,
                    "Чтобы расшифровать голосовое, ответьте на него командой /paste.",
                    replyToMessageId: msg.MessageId, ct: ct);
                return;
            }

            log.LogInformation("Message skipped: neither text nor caption (sticker, voice, service update or bare media).");
            return;
        }

        // Command name only – never the arguments, which are the user's content.
        var command = text.StartsWith('/') ? text.Split(' ', 2)[0] : null;
        var scope = adminChat != 0 && msg.Chat.Id == adminChat ? "admin" : msg.Chat.Type;

        // Bootstrap helper, answered in ANY chat: reports the id of the chat it is called
        // from. Configuring tg.admin_chat_id otherwise means guessing whether a group is
        // -id or -100id, and a wrong guess fails as an indistinguishable "chat not found".
        // A chat id is not a secret – it grants nothing to someone who is already in the
        // chat – so this needs no gate.
        if (text.StartsWith("/id", StringComparison.Ordinal))
        {
            log.LogInformation("/id answered for a {Scope} chat.", scope);
            await SayAsync(chat, msg.Chat.Id, $"""
                chat_id: {msg.Chat.Id}
                тип: {msg.Chat.Type}

                Прописать этот чат как админский:
                PUT /api/settings/tg.admin_chat_id  ->  {msg.Chat.Id}
                """, ct: ct);
            return;
        }

        // Answered in ANY chat, like /id. The point of /paste is the community chat:
        // someone dumps a 200-line log, anyone replies "/paste" and the wall becomes a
        // link. Privacy mode still applies – the bot only receives slash-commands here,
        // never ordinary group messages.
        if (text.StartsWith("/paste", StringComparison.Ordinal))
        {
            await HandlePasteWebhookAsync(msg, text, voice, db, cfg, chat, log, ct);
            return;
        }

        // In the admin chat, a reply to an "✏️ Правка XXXX" prompt carries the new text.
        if (adminChat != 0 && msg.Chat.Id == adminChat)
        {
            // Manual triggers for the weekly dilemma – the same code the scheduler runs,
            // so what you test by hand is what fires on Monday.
            if (text.StartsWith("/dilemma", StringComparison.Ordinal))
            {
                await SayAsync(chat, adminChat, await dilemmas.PostAsync(ct), ct: ct);
                return;
            }
            if (text.StartsWith("/reveal", StringComparison.Ordinal))
            {
                await SayAsync(chat, adminChat, await dilemmas.FollowUpAsync(TimeSpan.Zero, ct), ct: ct);
                return;
            }
            if (text.StartsWith("/question", StringComparison.Ordinal))
            {
                await SayAsync(chat, adminChat, await questions.PostAsync(ct), ct: ct);
                return;
            }
            if (text.StartsWith("/set", StringComparison.Ordinal))
            {
                await HandleSettingsAsync(msg, text, settings, chat, adminChat, log, ct);
                return;
            }

            log.LogInformation("Admin chat: {Command}.", command ?? "reply");

            if (EditTargetOf(msg.ReplyToMessage?.Text) is { } publicId)
            {
                var target = await anon.FindAsync(publicId, ct);
                var reply = target is null
                    ? $"Запрос {publicId} не найден."
                    : await anon.ApplyEditAsync(target, text, ct);
                await SayAsync(chat, adminChat, reply, ct: ct);
            }
            return;
        }

        // Anything outside a private chat is not ours (privacy mode keeps the bot
        // from seeing community chat messages anyway).
        if (!string.Equals(msg.Chat.Type, "private", StringComparison.Ordinal))
        {
            // /itogi in a group: the personal link must not land where anyone could tap it, and
            // /itogi off must not run on a group message either. Point to the private chat with
            // one button (the deep link carries nothing personal) under the asker's message.
            if (command is { } cc && (cc == "/challenge" || cc.StartsWith("/challenge@", StringComparison.Ordinal)))
            {
                log.LogInformation("{ChatType}: /challenge, sent the private-chat link.", msg.Chat.Type);
                var goChallenge = JsonSerializer.Serialize(new
                {
                    inline_keyboard = new object[][]
                    {
                        [new { text = "Получить пакет", url = $"https://t.me/{BotUsername}?start=challenge" }],
                    },
                });
                await chat.SendMessageAsync(new ChatMessage(msg.Chat.Id,
                    "Пакет и токен личные, поэтому выдаю их в личке с ботом:", goChallenge,
                    ReplyToMessageId: msg.MessageId), ct);
                return;
            }
            if (command is { } ca && (ca == "/access" || ca.StartsWith("/access@", StringComparison.Ordinal)))
            {
                log.LogInformation("{ChatType}: /access, sent the private-chat link.", msg.Chat.Type);
                var goAccess = JsonSerializer.Serialize(new
                {
                    inline_keyboard = new object[][]
                    {
                        [new { text = "Попросить доступ", url = $"https://t.me/{BotUsername}?start=access" }],
                    },
                });
                await chat.SendMessageAsync(new ChatMessage(msg.Chat.Id,
                    "Ссылка на отчеты личная, поэтому выдаю ее в личке с ботом:", goAccess,
                    ReplyToMessageId: msg.MessageId), ct);
                return;
            }
            if (command is { } c && (c == "/itogi" || c.StartsWith("/itogi@", StringComparison.Ordinal)))
            {
                log.LogInformation("{ChatType}: /itogi, sent the private-chat link.", msg.Chat.Type);
                var go = JsonSerializer.Serialize(new
                {
                    inline_keyboard = new object[][]
                    {
                        [new { text = "Открыть мои итоги", url = $"https://t.me/{BotUsername}?start=itogi" }],
                    },
                });
                await chat.SendMessageAsync(new ChatMessage(msg.Chat.Id,
                    "Итоги личные, поэтому открываются в личке с ботом:", go,
                    ReplyToMessageId: msg.MessageId), ct);
                return;
            }
            // The bot is an admin in the community chat, so Telegram hands it every
            // message there. This is the only view of how much traffic the bot sits in,
            // next to how often it is actually used – worth a line each.
            log.LogInformation("{ChatType}: message seen, no command for me.", msg.Chat.Type);
            return;
        }

        // The recap site's buttons are t.me/<bot>?start=itogi deep links, which arrive as
        // "/start itogi": answer them as /itogi, not with the help text.
        if (text.Trim() == "/start challenge")
        {
            await HandleChallengeAsync(msg, "/challenge", challenges, chat, log, ct);
            return;
        }

        if (text.Trim() == "/start access")
        {
            await HandleAccessAsync(msg, access, chat, log, ct);
            return;
        }

        if (text.Trim() == "/start itogi")
        {
            await HandleItogiAsync(msg, "/itogi", recaps, chat, log, ct);
            return;
        }

        if (text.StartsWith("/start", StringComparison.Ordinal) || text.StartsWith("/help", StringComparison.Ordinal))
        {
            log.LogInformation("DM {Command}: sent the help text.", command);
            await SayAsync(chat, msg.Chat.Id, StartText, ct: ct);
            return;
        }

        // Private chats only, like everything below the group check above: the reply holds a
        // personal link, and in a group anyone could tap it. In a group /itogi is ignored.
        if (text.StartsWith("/challenge", StringComparison.Ordinal))
        {
            await HandleChallengeAsync(msg, text, challenges, chat, log, ct);
            return;
        }

        if (command is "/access" || (command?.StartsWith("/access@", StringComparison.Ordinal) ?? false))
        {
            await HandleAccessAsync(msg, access, chat, log, ct);
            return;
        }

        if (text.StartsWith("/itogi", StringComparison.Ordinal))
        {
            await HandleItogiAsync(msg, text, recaps, chat, log, ct);
            return;
        }

        if (text.StartsWith("/status", StringComparison.Ordinal))
        {
            await HandleStatusAsync(msg, text, anon, chat, log, ct);
            return;
        }

        if (text.StartsWith("/search", StringComparison.Ordinal) || text.StartsWith("/find", StringComparison.Ordinal))
        {
            await HandleSearchAsync(msg, text, search, chat, log, ct);
            return;
        }

        if (text.StartsWith('/'))
        {
            log.LogInformation("DM {Command}: unknown command, staying quiet.", command);
            return;   // unknown command: stay quiet
        }

        // Code/log detection: a wall of text (300+ chars) with code-like patterns.
        // Suggest paste instead of silently turning it into an anonymous question.
        // An attachment with a caption and no command. We reach this only in a DM, so
        // answer instead of going quiet: the caption is usable, the attachment is not.
        if (string.IsNullOrEmpty(plainText))
        {
            log.LogInformation("DM: attachment with a {Length}-char caption and no command – offered /paste.", text.Length);
            await SayAsync(chat, msg.Chat.Id,
                "Файл я сохранить не могу, а подпись к нему – могу.\n\nОтветьте на свое сообщение с файлом командой /paste, и текст подписи станет ссылкой. Анонимный вопрос принимаю только текстом, без вложений.",
                replyToMessageId: msg.MessageId, ct: ct);
            return;
        }

        if (plainText.Length >= 300 && LooksLikeCode(plainText))
        {
            log.LogInformation("DM: {Length} chars look like code, offered /paste instead of an anon question.", plainText.Length);
            await SayAsync(chat, msg.Chat.Id,
                "Похоже на код, конфиг или лог.\n\nОтправьте /paste чтобы создать ссылку – она будет с вашим именем. Или повторите это же сообщение, если хотите отправить его как анонимный вопрос в чат.", ct: ct);
            return;
        }

        if (plainText.Length < MinTextLength)
        {
            log.LogInformation("DM rejected: {Length} chars, below the {Minimum}-char minimum.", plainText.Length, MinTextLength);
            await SayAsync(chat, msg.Chat.Id,
                "Слишком коротко. Опишите ситуацию хотя бы парой предложений – чату нужен контекст, чтобы ответить по делу.", ct: ct);
            return;
        }

        // The author's telegram id is hashed here and never stored raw. That is also
        // why we cannot notify them later – see /status below.
        var authorHash = ClientFingerprint.Hash($"tg|{msg.From?.Id}", cfg);
        var (outcome, row) = await anon.CreateAsync(plainText, "bot", authorHash, ct);
        // Id and length only. The text itself is the thing we promised not to keep.
        log.LogInformation("Anon request {Outcome} from a DM: {PublicId}, {Length} chars.", outcome, row.PublicId, plainText.Length);

        await SayAsync(chat, msg.Chat.Id, $"""
            Принято. Номер запроса: {row.PublicId}

            Админ проверит и опубликует его в чате анонимно. Я не сохранил ни ваш id,
            ни username – поэтому и написать вам о публикации не смогу.

            Проверить статус: /status {row.PublicId}
            """, ct: ct);
    }

    // Runtime settings from the admin chat: `/set` lists them with their effective
    // values, `/set <key> <value>` changes one. This is the point of moving settings
    // into the database – turning the bot off is a message, not a deploy.
    private static async Task HandleSettingsAsync(
        Message msg, string text, SettingsService settings, IChatSender chat, long adminChat, ILogger log, CancellationToken ct)
    {
        var parts = text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (parts.Length < 3)
        {
            var lines = new List<string> { "⚙️ Настройки бота", "" };
            foreach (dynamic s in await settings.DescribeAsync(ct))
                lines.Add($"{s.key} = {s.value}  ({s.source})\n    {s.Description}");
            lines.Add("");
            lines.Add("Изменить: /set <ключ> <значение>");
            log.LogInformation("/set listed the settings catalog.");
            await SayAsync(chat, adminChat, string.Join("\n", lines), ct: ct);
            return;
        }

        var error = await settings.SetAsync(parts[1], parts[2], msg.From?.Id, ct);
        if (error is null)
            log.LogWarning("Setting changed from the admin chat: {Key} = {Value}.", parts[1], parts[2]);
        else
            log.LogInformation("Setting {Key} rejected: {Error}", parts[1], error);

        await SayAsync(chat, adminChat,
            error ?? $"✅ {parts[1]} = {parts[2]}. Применится в течение 5 минут (кэш настроек).", ct: ct);
    }

    private static async Task HandleStatusAsync(Message msg, string text, AnonService anon, IChatSender chat, ILogger log, CancellationToken ct)
    {
        var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            log.LogInformation("/status called without a ticket number.");
            await SayAsync(chat, msg.Chat.Id, "Формат: /status A7F3K2 – номер из ответа на ваш запрос.", ct: ct);
            return;
        }

        // The lookup is by the public id alone, which is exactly why it reveals
        // nothing: we cannot check that the asker is the author, and there is no
        // author to check against.
        var row = await anon.FindAsync(parts[1].ToUpperInvariant(), ct);
        log.LogInformation("/status {PublicId}: {Result}.",
            parts[1].ToUpperInvariant(), row is null ? "not found" : AnonService.StatusRu(row.Status));

        await SayAsync(chat, msg.Chat.Id,
            row is null
                ? "Запрос с таким номером не найден. Проверьте номер."
                : $"Запрос {row.PublicId}: {AnonService.StatusRu(row.Status)}.", ct: ct);
    }

    // ── «Итоги» ─────────────────────────────────────────────────────────────

    // ── Agent challenges ──────────────────────────────────────────────────────────

    // The challenge on offer. One at a time; the next one changes this slug.
    private const string CurrentChallenge = "patch-01";

    // `/challenge py|ts` – the member's pack link and a fresh token for verify --submit. Without a
    // language it asks for one. Private chats only (a token is personal); the group gets a button.
    // Never logs the user id or the token.
    private static async Task HandleChallengeAsync(
        Message msg, string text, ChallengeService challenges, IChatSender chat, ILogger log, CancellationToken ct)
    {
        if (msg.From is not { Id: > 0 } from)
        {
            log.LogInformation("/challenge without a sender, ignored.");
            return;
        }

        var arg = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [_, var a] ? a : null;

        // `/challenge name <имя>` / `/challenge name off`: how (and whether) to appear in the official results.
        if (arg is not null && (arg == "name" || arg.StartsWith("name ", StringComparison.OrdinalIgnoreCase)))
        {
            var value = arg.Length > 4 ? arg[4..].Trim() : "";
            var off = value.Length == 0 || value.Equals("off", StringComparison.OrdinalIgnoreCase);
            var stored = await challenges.SetNameAsync(from.Id, off ? null : value, ct);
            log.LogInformation("/challenge name: {State}.", stored is null ? "anonymous" : "named");
            await SayAsync(chat, msg.Chat.Id, stored is null
                ? "Готово: в результатах вы анонимны – вас посчитают, но не назовут. Показать имя: /challenge name Ваше имя"
                : $"Готово: в опубликованных результатах вы будете «{stored}». Стать анонимным: /challenge name off", ct: ct);
            return;
        }

        // `/challenge me`: own packs and results, nobody else's.
        if (arg is not null && arg.Equals("me", StringComparison.OrdinalIgnoreCase))
        {
            var me = await challenges.MeAsync(CurrentChallenge, from.Id, ct);
            if (me is null || me.Packs.Count == 0)
            {
                await SayAsync(chat, msg.Chat.Id, "У вас пока нет пакета. Возьмите его: /challenge py или /challenge ts", ct: ct);
                return;
            }
            var lines = new List<string> { "🧩 Ваш челлендж:" };
            foreach (var p in me.Packs)
            {
                var line = $"• {p.Lang}, вариант {p.Variant}: отправок – {p.Submissions}";
                if (p.Best is { } b) line += $", лучший тренировочный результат – {b.Found} из {b.Total}, ложных – {b.FalsePositives}";
                if (p.LastMode == ChallengeModes.Official) line += ", официальная отправка принята";
                lines.Add(line + ".");
            }
            lines.Add(me.DisplayName is null
                ? "В результатах вы анонимны. Показать имя: /challenge name Ваше имя"
                : $"В результатах вы – «{me.DisplayName}». Стать анонимным: /challenge name off");
            await SayAsync(chat, msg.Chat.Id, string.Join('\n', lines), ct: ct);
            return;
        }

        var lang = ChallengeService.ParseLang(arg);
        if (lang is null)
        {
            await SayAsync(chat, msg.Chat.Id, """
                🧩 «Патч, который выглядит отлично»: агент сделал аккуратный PR с зелеными тестами, но в нем спрятаны настоящие дефекты.
                Найдите их вместе со своим агентом – Claude Code, Codex, Cursor или локальной моделью.

                Выберите язык пакета:
                /challenge py – Python
                /challenge ts – TypeScript

                Еще: /challenge me – ваши пакеты и результаты; /challenge name Имя – как вас показать в итогах (по умолчанию вы анонимны).
                """, ct: ct);
            return;
        }

        var result = await challenges.AssignAsync(CurrentChallenge, from.Id, lang, ct);
        if (result is null)
        {
            log.LogInformation("/challenge: no open challenge.");
            await SayAsync(chat, msg.Chat.Id, "Сейчас открытого челленджа нет. Следите за анонсами в чате сообщества.", ct: ct);
            return;
        }

        var mode = result.Mode == ChallengeModes.Official
            ? "Это официальный раунд: засчитывается последняя отправка, результаты – после закрытия."
            : "Это тренировочный раунд: после отправки сразу увидите, сколько дефектов найдено.";
        var keyboard = JsonSerializer.Serialize(new
        {
            inline_keyboard = new object[][] { [new { text = "Скачать пакет", url = result.PackUrl }] },
        });
        log.LogInformation("/challenge: issued a {Lang} pack.", lang);
        // HTML, so the token and the commands are <code> (one tap copies them) and file names like
        // CHALLENGE.md stop being autolinked. Every inserted value is escaped.
        static string H(string s) => System.Net.WebUtility.HtmlEncode(s);
        var submit = lang == "python" ? "python3 verify.py --submit" : "node verify.mjs --submit";
        await chat.SendMessageAsync(new ChatMessage(msg.Chat.Id, $"""
            🧩 <b>Ваш пакет: {H(result.Lang)}, вариант {H(result.Variant)}</b>

            1. Скачайте и распакуйте: {H(result.PackUrl)}
            2. Прочитайте <code>CHALLENGE.md</code> и ищите дефекты вместе с агентом.
            3. Сохраните токен в файл <code>.challenge-token</code> в папке пакета (нажмите на токен, чтобы скопировать):

            <code>{H(result.Token)}</code>

            4. Отправьте находки: <code>{H(submit)}</code>

            {H(mode)} Токен личный: новый /challenge выдает новый, старый перестает работать.

            Пошаговая инструкция: https://teamleads.kz/challenge/how/
            """, keyboard, ParseMode: "HTML"), ct);
    }

    // The deep link target for /itogi asked in a group (t.me/<bot>?start=itogi).
    private const string BotUsername = "temlead_helper_bot";

    private const string ItogiText = """
        🎄 Итоги 2026: ваш год в чате «Тимлид не кодит».
        Собраны только из открытого чата сообщества, а темы по вашим сообщениям кратко пересказала языковая модель.
        /itogi off – убрать вас с карточек других участников и удалить ваши итоги.
        """;

    // `/itogi` – two buttons into the recap site: the Mini App (Telegram signs who you are)
    // and a browser link carrying a fresh random 30-day token, for a desktop. The token holds
    // no user id; only its hash is stored. `/itogi off|on` – the
    // opt-out. Never logs the user id: an opt-out list in a log file is a membership list.
    private static async Task HandleItogiAsync(
        Message msg, string text, RecapService recaps, IChatSender chat, ILogger log, CancellationToken ct)
    {
        if (msg.From is not { Id: > 0 } from)
        {
            log.LogInformation("/itogi without a sender, ignored.");
            return;
        }

        var arg = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [_, var a]
            ? a.ToLowerInvariant()
            : "";

        if (arg == "off")
        {
            var deleted = await recaps.OptOutAsync(from.Id, ct);
            log.LogInformation("/itogi off: opted out, {Deleted} recap rows deleted.", deleted);
            await SayAsync(chat, msg.Chat.Id, """
                Готово. Ваши итоги удалены, а на карточках других участников вас больше не будет.
                Передумаете – /itogi on.
                """, ct: ct);
            return;
        }

        if (arg == "on")
        {
            var withdrawn = await recaps.OptInAsync(from.Id, ct);
            log.LogInformation("/itogi on: {Result}.", withdrawn ? "opt-out withdrawn" : "was not opted out");
            await SayAsync(chat, msg.Chat.Id, """
                Готово, вы снова в итогах. Ваши карточки вернутся со следующим пересчетом данных.
                """, ct: ct);
            return;
        }

        var site = recaps.Options.SiteUrl;
        var token = await recaps.IssueLinkTokenAsync(from.Id, ct);
        var keyboard = JsonSerializer.Serialize(new
        {
            inline_keyboard = new object[][]
            {
                [new { text = "Открыть мой 2026", web_app = new { url = $"{site}/me/" } }],
                [new { text = "Открыть в браузере", url = $"{site}/me/#t={token}" }],
            },
        });

        log.LogInformation("/itogi: sent the recap buttons.");
        await chat.SendMessageAsync(new ChatMessage(msg.Chat.Id, ItogiText, keyboard), ct);
    }

    // ── access to the meetup reports ────────────────────────────────────────
    //
    // Private chats only (the group branch above points here). The member check, the admin
    // card and the one-time link are AccessService's; this only turns the outcome into words.
    private static async Task HandleAccessAsync(
        Message msg, TeamleadsBackend.Access.AccessService access, IChatSender chat, ILogger log, CancellationToken ct)
    {
        if (msg.From is not { Id: > 0 } from)
        {
            log.LogInformation("/access without a sender, ignored.");
            return;
        }

        var display = from.GetDisplayName() + (string.IsNullOrWhiteSpace(from.Username) ? "" : $" @{from.Username}");
        var outcome = await access.RequestAsync(from.Id, display, ct);
        var reply = outcome switch
        {
            TeamleadsBackend.Access.AccessService.RequestOutcome.Created =>
                "Запрос отправлен админам. Когда его одобрят, я пришлю одноразовую ссылку – она действует 30 минут, а после входа отчеты открыты 2 дня.",
            TeamleadsBackend.Access.AccessService.RequestOutcome.AlreadyPending =>
                "Ваш запрос уже у админов. Как только его одобрят, я пришлю ссылку.",
            TeamleadsBackend.Access.AccessService.RequestOutcome.NotMember =>
                "Отчеты встреч открыты только участникам чата сообщества «Тимлид не кодит» – t.me/teamleads_kz. Вступите в чат и напишите /access еще раз.",
            TeamleadsBackend.Access.AccessService.RequestOutcome.CheckFailed =>
                "Не получилось проверить участие в чате. Попробуйте чуть позже.",
            _ => "Выдача доступа сейчас не настроена. Напишите админам чата.",
        };
        log.LogInformation("DM /access: {Outcome}.", outcome);
        await SayAsync(chat, msg.Chat.Id, reply, ct: ct);
    }

    // ── callbacks ───────────────────────────────────────────────────────────

    private static async Task HandleCallbackAsync(
        CallbackQuery cb, AnonService anon, TeamleadsBackend.Access.AccessService access,
        IChatSender chat, long adminChat, ILogger log, CancellationToken ct)
    {
        // Only buttons pressed inside the admin chat count. Callback data is
        // attacker-controllable in general, so the chat check is the real gate.
        if (adminChat == 0 || cb.Message?.Chat.Id != adminChat)
        {
            log.LogWarning("Callback rejected: pressed outside the admin chat (tg.admin_chat_id {Configured}).",
                adminChat == 0 ? "is not configured" : "does not match");
            await chat.AnswerCallbackAsync(new CallbackAnswer(cb.Id, "Недоступно."), ct);
            return;
        }

        var parts = (cb.Data ?? "").Split(':');
        if (parts is ["access", var accessAction, var accessId])
        {
            var request = await access.FindAsync(accessId, ct);
            if (request is null)
            {
                log.LogWarning("Callback access:{Action}:{PublicId} – no such request.", accessAction, accessId);
                await chat.AnswerCallbackAsync(new CallbackAnswer(cb.Id, "Запрос не найден."), ct);
                return;
            }

            var by = cb.From?.Id ?? 0;
            var accessAnswer = accessAction switch
            {
                "ok" => await access.ApproveAsync(request, by, ct),
                "no" => await access.RejectAsync(request, by, ct),
                _ => "",
            };
            log.LogInformation("Callback access:{Action}:{PublicId} -> {Answer}", accessAction, accessId, accessAnswer);
            await chat.AnswerCallbackAsync(new CallbackAnswer(cb.Id, accessAnswer), ct);
            return;
        }

        if (parts is not ["anon", var action, var publicId])
        {
            log.LogWarning("Callback ignored: unrecognised callback_data shape.");
            await chat.AnswerCallbackAsync(new CallbackAnswer(cb.Id), ct);
            return;
        }

        var row = await anon.FindAsync(publicId, ct);
        if (row is null)
        {
            log.LogWarning("Callback anon:{Action}:{PublicId} – no such request.", action, publicId);
            await chat.AnswerCallbackAsync(new CallbackAnswer(cb.Id, "Запрос не найден."), ct);
            return;
        }

        var adminId = cb.From?.Id ?? 0;
        var answer = action switch
        {
            "pub" => await anon.PublishAsync(row, adminId, ct),
            "rej" => await anon.RejectAsync(row, adminId, ct),
            "edit" => await PromptEditAsync(row.PublicId, chat, adminChat, ct),
            _ => "",
        };

        log.LogInformation("Callback anon:{Action}:{PublicId} -> {Answer}", action, publicId, answer);
        await chat.AnswerCallbackAsync(new CallbackAnswer(cb.Id, answer), ct);
    }

    private static async Task<string> PromptEditAsync(string publicId, IChatSender chat, long adminChat, CancellationToken ct)
    {
        await SayAsync(chat, adminChat, $"""
            ✏️ Правка {publicId}
            Ответьте на это сообщение новым текстом – он заменит исходный.
            Обычный случай: убрать детали, по которым автора можно вычислить.
            """, ct: ct);
        return "Ответьте на сообщение ниже.";
    }

    // Pulls the request id out of the prompt we sent, so the edit flow needs no
    // extra state (no "awaiting reply" column, nothing to expire).
    private static string? EditTargetOf(string? promptText)
    {
        const string marker = "✏️ Правка ";
        if (promptText is null || !promptText.StartsWith(marker, StringComparison.Ordinal)) return null;
        var id = promptText[marker.Length..].Split('\n', 2)[0].Trim();
        return id.Length is > 0 and <= 12 ? id : null;
    }

    private static bool FixedTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    // ── search ──────────────────────────────────────────────────────────────

    private const string SiteUrl = "https://teamleads.kz/";

    // Opens a private chat with the bot from the inline results strip. start_parameter
    // is required for the button to appear at all; the bot answers /start either way.
    private static object PmButton(string text) => new { text, start_parameter = "search" };

    private static async Task HandleInlineQueryAsync(
        InlineQuery inline, SearchService search, TelegramClient tg, ILogger log, CancellationToken ct)
    {
        var query = inline.Query?.Trim() ?? "";

        // Nothing typed yet: no results to show, but the button explains what this is.
        // cache_time 0 – the next keystroke must re-query, not reuse this answer.
        if (string.IsNullOrWhiteSpace(query))
        {
            log.LogInformation("Inline query: empty, answered with the prompt button.");
            await tg.AnswerInlineQueryAsync(inline.Id, [], cacheTime: 0,
                button: PmButton("Поиск по архиву: наберите запрос"), ct: ct);
            return;
        }

        var hits = await search.SearchAsync(query, limit: 10, ct: ct);

        // No hits (or the index failed to load). One card, so the user sees an answer
        // instead of an empty popup, and a button into the bot – "не нашлось" is
        // exactly when someone should be asking the chat instead.
        if (hits.Count == 0)
        {
            await tg.AnswerInlineQueryAsync(inline.Id, [new
            {
                type = "article",
                id = "empty",
                title = $"Ничего не найдено по «{query}»",
                description = "Отправить ссылку на архив сообщества",
                url = SiteUrl,
                input_message_content = new
                {
                    message_text = $"🔍 По запросу «{query}» в архиве ничего не нашлось.\n\nВесь архив: {SiteUrl}",
                    disable_web_page_preview = false,
                },
            }], cacheTime: 30, button: PmButton("Не нашлось? Спросите чат анонимно"), ct: ct);
            log.LogInformation("Inline query «{Query}»: no hits.", query);
            return;
        }
        var results = hits.Select((h, i) => new
        {
            type = "article",
            // Ids only have to be unique within one answer. Hashing the url added
            // nothing and Math.Abs(int.MinValue) throws.
            id = $"s{i}",
            title = $"{h.Section}: {h.Title}",
            description = h.Snippet,
            url = h.Url,
            // No parse_mode, like every other message this bot sends: the snippet is
            // raw article prose and will eventually contain a stray _ or * that makes
            // Telegram reject the whole result with "can't parse entities".
            input_message_content = new
            {
                message_text = $"{h.Section} {h.Title}\n\n{h.Snippet}\n\n🔗 {h.Url}",
                disable_web_page_preview = false,
            }
        }).ToList();

        var sent = await tg.AnswerInlineQueryAsync(inline.Id, results, cacheTime: 60, ct: ct);
        if (sent.Ok) log.LogInformation("Inline query «{Query}»: {Count} hits.", query, results.Count);
        else log.LogWarning("Inline query «{Query}»: {Count} hits but answerInlineQuery failed: {Error}", query, results.Count, sent.Error);
    }

    private static async Task HandleSearchAsync(
        Message msg, string text, SearchService search, IChatSender chat, ILogger log, CancellationToken ct)
    {
        var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            log.LogInformation("/search called without a query.");
            await SayAsync(chat, msg.Chat.Id,
                "Укажите ключевые слова для поиска по архиву.\nПример: /search 1-on-1 или /find бас фактор", ct: ct);
            return;
        }

        var query = parts[1];
        var hits = await search.SearchAsync(query, limit: 5, ct: ct);
        log.LogInformation("/search «{Query}»: {Count} hits.", query, hits.Count);

        if (hits.Count == 0)
        {
            await SayAsync(chat, msg.Chat.Id,
                $"По запросу «{query}» ничего не найдено в архиве. Попробуйте сформулировать иначе.", ct: ct);
            return;
        }

        var lines = new List<string> { $"🔍 Результаты поиска по «{query}»:", "" };
        foreach (var h in hits)
        {
            lines.Add($"{h.Section} {h.Title}");
            if (!string.IsNullOrWhiteSpace(h.Snippet)) lines.Add($"   {h.Snippet}");
            lines.Add($"   {h.Url}");
            lines.Add("");
        }

        await SayAsync(chat, msg.Chat.Id, string.Join("\n", lines).TrimEnd(), ct: ct);
    }

    // ── paste ────────────────────────────────────────────────────────────────

    private static async Task HandlePasteWebhookAsync(
        Message msg, string text, VoicePasteService voice, AppDbContext db, IConfiguration cfg, IChatSender chat, ILogger log, CancellationToken ct)
    {
        // "/paste <текст>" pastes what the sender typed; a bare "/paste" in reply to a
        // message pastes THAT message. The second form is the one used in the community
        // chat, and it is also why authorship has to follow the content, not the command.
        var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // A bare "/paste" on a voice message transcribes it. Inline text still wins – an
        // explicit "/paste <текст>" means that text, whatever the command replies to.
        if (parts.Length < 2 && msg.ReplyToMessage is { Voice: { } recorded } voiceMessage)
        {
            var speaker = voiceMessage.From ?? new User(0);
            await voice.HandleAsync(new VoiceRequest(
                ChatId: msg.Chat.Id,
                ChatType: msg.Chat.Type,
                CommandMessageId: msg.MessageId,
                VoiceMessageId: voiceMessage.MessageId,
                FileId: recorded.FileId,
                FileUniqueId: recorded.FileUniqueId,
                DurationSeconds: recorded.Duration,
                FileSize: recorded.FileSize,
                RequesterId: msg.From?.Id,
                AuthorId: voiceMessage.From?.Id,
                AuthorName: speaker.GetDisplayName().Truncate(120)), ct);
            return;
        }
        // Body, not Text: a screenshot of a stack trace with the trace pasted underneath
        // keeps that text in `caption`, and that is exactly what people reply to.
        var replied = msg.ReplyToMessage?.Body;
        var fromReply = parts.Length < 2 && !string.IsNullOrWhiteSpace(replied);
        var content = fromReply ? replied : parts.Length >= 2 ? parts[1] : null;
        var author = fromReply ? msg.ReplyToMessage!.From : msg.From;

        if (string.IsNullOrWhiteSpace(content))
        {
            var isPrivate = string.Equals(msg.Chat.Type, "private", StringComparison.Ordinal);

            // Telegram strips reply_to_message from command updates while the bot is in
            // privacy mode, so "ответьте на простыню" silently does nothing in a group.
            // Say so rather than repeating the hint the user just followed.
            log.LogInformation(
                "/paste rejected in a {ChatType} chat: no inline text; reply_to_message {ReplyState}.",
                msg.Chat.Type,
                msg.ReplyToMessage is null ? "absent (bot must be re-added to the group as an admin)"
                    : msg.ReplyToMessage.Body is null ? "present but carries neither text nor caption (sticker or bare media)"
                    : "present with text");

            var reason = msg.ReplyToMessage is { Body: null }
                ? "В том сообщении нет текста – ни подписи, ни сообщения. Стикер или картинку без подписи в paste не свернуть."
                : isPrivate
                    ? "Отправьте текст сразу командой:\n\n/paste ваш код, лог или конфиг"
                    : "Текст сообщения, на которое вы ответили, до меня не дошел – в группе Telegram отдает мне только саму команду.\n\nПока работает так: /paste и текст одним сообщением. Чтобы ловить ответы на чужие сообщения, у бота нужно выключить privacy mode или сделать его админом чата.";

            await SayAsync(chat, msg.Chat.Id, reason, replyToMessageId: msg.MessageId, ct: ct);
            return;
        }

        if (content.Length < 10)
        {
            log.LogInformation("/paste rejected: {Length} chars, below the 10-char minimum.", content.Length);
            await SayAsync(chat, msg.Chat.Id, "Слишком коротко. Минимум 10 символов.", replyToMessageId: msg.MessageId, ct: ct);
            return;
        }

        if (content.Length > 64 * 1024)
        {
            log.LogInformation("/paste rejected: {Length} chars, over the 64 KB limit.", content.Length);
            await SayAsync(chat, msg.Chat.Id, "Слишком длинно. Максимум 64 КБ.", replyToMessageId: msg.MessageId, ct: ct);
            return;
        }

        var language = LanguageDetector.Detect(content);
        var publicId = await GeneratePasteIdAsync(db, ct);
        var authorName = (author ?? new User(0)).GetDisplayName().Truncate(120);

        db.Pastes.Add(new Paste
        {
            PublicId = publicId,
            Content = content,
            Language = language,
            AuthorName = authorName,
            AuthorTgId = author?.Id,
            Source = "bot",
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(7),
        });
        await db.SaveChangesAsync(ct);

        log.LogInformation("Paste {PublicId} created from {Scope} ({Mode}): {Length} chars, language {Language}.",
            publicId, msg.Chat.Type, fromReply ? "reply" : "inline text", content.Length, language);

        // Replying threads the link under the original wall of text, so the chat can
        // collapse it. In a DM the reply target is simply the command itself.
        // Preview left on: that card is where the Instant View button lives.
        await SayAsync(chat, msg.Chat.Id,
            $"📋 Paste: {PasteLink(publicId, cfg)}\n\nЯзык: {LanguageLabel(language)}, автор: {authorName}",
            replyToMessageId: fromReply ? msg.ReplyToMessage!.MessageId : msg.MessageId,
            disablePreview: false, ct: ct);
    }

    private static bool LooksLikeCode(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        if (lines.Length < 3) return false;

        var specialCount = 0;
        var totalCount = 0;
        var longLineCount = 0;
        var braces = 0;

        foreach (var line in lines.Take(30))
        {
            totalCount += line.Length;
            if (line.Length > 80) longLineCount++;

            foreach (var ch in line)
            {
                if (ch is '{' or '}' or '[' or ']' or '(' or ')' or '=' or ':' or ';' or '<' or '>' or '|'
                    or '&' or '!' or '@' or '#' or '$' or '%' or '^' or '*' or '\\' or '"' or '\'')
                    specialCount++;
            }
            if (line.Contains('{') && line.Contains('}')) braces++;
        }

        var ratio = (double)specialCount / Math.Max(1, totalCount);
        var hasLongLines = longLineCount >= 2;
        var hasStructure = braces >= 3;

        return ratio > 0.03 || hasLongLines || hasStructure;
    }

    private static async Task<string> GeneratePasteIdAsync(AppDbContext db, CancellationToken ct)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ23456789";

        for (var attempt = 0; attempt < 5; attempt++)
        {
            var chars = new char[7];
            for (var i = 0; i < chars.Length; i++)
                chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
            var id = new string(chars);
            if (!await db.Pastes.AnyAsync(p => p.PublicId == id, ct)) return id;
        }

        var fallback = new char[12];
        for (var i = 0; i < fallback.Length; i++)
            fallback[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        return new string(fallback);
    }

    private static string LanguageLabel(string lang) => lang switch
    {
        "go" => "Go",
        "python" => "Python",
        "json" => "JSON",
        "yaml" => "YAML",
        "sql" => "SQL",
        "rust" => "Rust",
        "bash" => "Bash",
        "markdown" => "Markdown",
        "plaintext" => "code",
        _ => "text",
    };

    // A paste url, wrapped for Instant View when PASTE_IV_RHASH is set.
    //
    // Telegram only renders IV for a domain once its template is approved. Until then
    // the editor's rHash makes t.me/iv?url=…&rhash=… work for everyone, so the setting
    // is a stopgap: clear the env var after approval and the plain url gets IV natively.
    // Template lives in backend/paste.instant-view.rules.
    internal static string PasteLink(string publicId, IConfiguration cfg)
    {
        var url = $"https://teamleads.kz/p/{publicId}/";
        var rhash = cfg["PASTE_IV_RHASH"];
        return string.IsNullOrWhiteSpace(rhash)
            ? url
            : $"https://t.me/iv?url={Uri.EscapeDataString(url)}&rhash={Uri.EscapeDataString(rhash)}";
    }

    // ── payloads ────────────────────────────────────────────────────────────
    // Only the fields we act on. Telegram adds fields constantly; unknown ones
    // are ignored, and nothing here is persisted beyond the hashed author id.

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    private sealed record Update(
        [property: JsonPropertyName("message")] Message? Message,
        [property: JsonPropertyName("callback_query")] CallbackQuery? CallbackQuery,
        [property: JsonPropertyName("inline_query")] InlineQuery? InlineQuery);

    private sealed record InlineQuery(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("from")] User? From,
        [property: JsonPropertyName("query")] string Query);

    private sealed record Message(
        [property: JsonPropertyName("message_id")] long MessageId,
        [property: JsonPropertyName("chat")] Chat Chat,
        [property: JsonPropertyName("from")] User? From,
        [property: JsonPropertyName("text")] string? Text,
        // A photo, document or video carries its text here, not in `text` – and that
        // includes any command typed alongside the attachment.
        [property: JsonPropertyName("caption")] string? Caption,
        [property: JsonPropertyName("reply_to_message")] Message? ReplyToMessage,
        [property: JsonPropertyName("voice")] Voice? Voice = null)
    {
        // What a human would call "the text of this message", wherever Telegram put it.
        public string? Body => string.IsNullOrWhiteSpace(Text) ? Caption : Text;
    }

    // file_unique_id survives forwarding, file_id may not – see VoiceTranscription.
    private sealed record Voice(
        [property: JsonPropertyName("file_id")] string FileId,
        [property: JsonPropertyName("file_unique_id")] string FileUniqueId,
        [property: JsonPropertyName("duration")] int Duration,
        [property: JsonPropertyName("file_size")] long? FileSize = null);

    private sealed record Chat(
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("type")] string Type);

    private sealed record User(
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("first_name")] string FirstName = "",
        [property: JsonPropertyName("last_name")] string LastName = "",
        [property: JsonPropertyName("username")] string? Username = null)
    {
        public string GetDisplayName()
        {
            var name = $"{FirstName} {LastName}".Trim();
            return name.Length > 0 ? name : $"tg{Id}";
        }
    }

    private sealed record CallbackQuery(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("from")] User? From,
        [property: JsonPropertyName("data")] string? Data,
        [property: JsonPropertyName("message")] Message? Message);
}

file static class StringTruncate
{
    public static string Truncate(this string text, int limit) =>
        text.Length <= limit ? text : string.Concat(text.AsSpan(0, limit - 1), "…");
}
