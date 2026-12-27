using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using TS3AudioBot;
using TS3AudioBot.Audio;
using TS3AudioBot.CommandSystem;
using TS3AudioBot.Plugins;
using TS3AudioBot.ResourceFactories;
using TSLib;
using TSLib.Helper;
using TSLib.Messages;

public class YtpPlugin : IBotPlugin
{
	const string Brand = "[B][COLOR=#ff0000]MʏGᴀᴍɪɴɢ⚙️[/COLOR][/B]";

	static readonly string[] Welcome =
	{
		Brand + "[COLOR=#bbc617] پخش مستقیم با اسم آهنگ/خواننده/آلبوم از یوتوب [/COLOR] [COLOR=#0055ff] ~ [/COLOR][U][COLOR=#55007f][U][COLOR=#ffaa00]!ytp[/COLOR][COLOR=#0055ff] MUSIC NAME [/COLOR] [/U]",
		Brand + "[COLOR=#bbc617] پخش مستقیم با لینک [/COLOR] [COLOR=#0055ff] ~ [/COLOR][U][COLOR=#55007f][U][COLOR=#ffaa00]!play[/COLOR][COLOR=#0055ff] LINK VIDEO & MUSIC[/COLOR] [/U]",
		Brand + "[COLOR=#bbc617] جستجوی با کلمه کلیدی و دیدن نتایج[/COLOR] [COLOR=#0055ff] ~ [/COLOR][U][COLOR=#55007f][U][COLOR=#ffaa00]!yt[/COLOR][COLOR=#0055ff] MUSIC & VIDEO NAME [/COLOR] [/U]",
		Brand + "[COLOR=#bbc617] سایر دستورات[/COLOR] [COLOR=#0000ff]{[/COLOR][COLOR=#ffaa00]!v 0-100 ┃ !stop ┃ !start ┃ !pause ┃ !next ┃ !repeat all ┃ !repeat one ┃ !repeat off [/COLOR][COLOR=#0000ff]}[/COLOR]",
	};

	const string Searching = "[B][COLOR=#ff0000]MʏGᴀᴍɪɴɢ[/COLOR][/B][COLOR=#80a5f5]:درحال جستجوی موسیقی مد نظر شما هستیم [COLOR=#ff2fb1]لطفا منتظر بمانید[/COLOR][/COLOR]";
	const string InfoHeader = "[B][COLOR=#00aa00]The Song [/COLOR][/B][B][COLOR=#ffff00]Info:[/COLOR][/B]";

	readonly PlayManager play;
	readonly Player player;
	readonly Ts3Client ts;
	readonly ResolveContext resolver;
	readonly CancellationTokenSource stop = new CancellationTokenSource();
	readonly Dictionary<Uid, DateTime> lastUse = new Dictionary<Uid, DateTime>();
	readonly HashSet<Uid> warned = new HashSet<Uid>();
	readonly Bot bot;
	AsyncEventHandler<TextMessage> botHandler;
	bool commander;
	bool commanderDenied;

	public YtpPlugin(Bot bot, PlayManager play, Player player, Ts3Client ts, ResolveContext resolver)
	{
		this.bot = bot;
		this.play = play;
		this.player = player;
		this.ts = ts;
		this.resolver = resolver;
	}

	public void Initialize()
	{
		play.AfterResourceStarted += OnStarted;
		_ = Blink();
		HookAntiSpam();
	}

	public void Dispose()
	{
		stop.Cancel();
		if (botHandler != null)
		{
			ts.OnMessageReceived -= OnMessage;
			ts.OnMessageReceived += botHandler;
		}
		play.AfterResourceStarted -= OnStarted;
	}

	// Anti spam for ALL chat commands: put a filter in front of the bot's own message handler.
	void HookAntiSpam()
	{
		try
		{
			var method = typeof(Bot).GetMethod("OnMessageReceived", BindingFlags.Instance | BindingFlags.NonPublic);
			botHandler = (AsyncEventHandler<TextMessage>)method.CreateDelegate(typeof(AsyncEventHandler<TextMessage>), bot);
			ts.OnMessageReceived -= botHandler;
			ts.OnMessageReceived += OnMessage;
			NLog.LogManager.GetLogger("TS3AudioBot.YtpPlugin").Info("anti spam active");
		}
		catch (Exception ex)
		{
			botHandler = null;
			NLog.LogManager.GetLogger("TS3AudioBot.YtpPlugin").Warn(ex, "anti spam could not be activated");
		}
	}

	[AsyncMethodBuilder(typeof(TrimSafeBuilder))]
	async Task OnMessage(object sender, TextMessage msg)
	{
		var text = msg?.Message?.Trim();
		bool isCommand = text != null && text.Length >= 2 && text[0] == '!' && char.IsLetter(text[1]);
		if (isCommand)
		{
			// one command per user every 5 seconds, warn only once per window
			var uid = msg.InvokerUid ?? Uid.Anonymous;
			if (lastUse.TryGetValue(uid, out var last) && DateTime.UtcNow - last < TimeSpan.FromSeconds(5))
			{
				if (warned.Add(uid))
				{
					const string wait = "لطفا 5 ثانیه صبر کنید.";
					if (msg.Target == TextMessageTargetMode.Private)
						await ts.SendMessage(wait, msg.InvokerId);
					else
						await ts.SendChannelMessage(wait);
				}
				return;
			}
			lastUse[uid] = DateTime.UtcNow;
			warned.Remove(uid);
		}
		await botHandler(sender, msg);
	}

	// Runs on the bot's own scheduler: only await, never block.
	[AsyncMethodBuilder(typeof(TrimSafeBuilder))]
	async Task Blink()
	{
		while (!stop.IsCancellationRequested)
		{
			await Task.Delay(1000);
			if (commanderDenied) continue;
			bool wanted = play.IsPlaying && !player.Paused && !commander;
			if (wanted == commander) continue;
			try
			{
				await ts.SetChannelCommander(wanted);
				commander = wanted;
			}
			catch (Exception)
			{
				// no permission (or flood limit): do not try again
				commanderDenied = true;
			}
		}
	}

	[Command("mgwelcome")]
	[AsyncMethodBuilder(typeof(TrimSafeBuilder))]
	public async Task CommandWelcome()
	{
		// send all at once (order is kept), then wait for the server replies
		var sends = new List<Task>();
		foreach (var line in Welcome)
			sends.Add(ts.SendChannelMessage(line));
		foreach (var send in sends)
			await send;
	}

	[Command("ytp")]
	[AsyncMethodBuilder(typeof(TrimSafeBuilder))]
	public async Task CommandYtp(ClientCall call, params string[] words)
	{
		var query = string.Join(" ", words).Trim();
		if (query.Length == 0)
		{
			await Reply(call, "[COLOR=#ffaa00]!ytp[/COLOR] MUSIC NAME");
			return;
		}
		await Reply(call, Searching);
		var results = await resolver.Search("youtube", query, CancellationToken.None);
		if (results.Count == 0)
		{
			await Reply(call, "نتیجه‌ای پیدا نشد");
			return;
		}
		await play.Play(call, results[0]);
	}

	Task Reply(ClientCall call, string message)
		=> call.Visibility == TextMessageTargetMode.Private && call.ClientId.HasValue
			? ts.SendMessage(message, call.ClientId.Value)
			: ts.SendChannelMessage(message);

	Task OnStarted(object sender, PlayInfoEventArgs e)
	{
		_ = Announce(e);
		return Task.CompletedTask;
	}

	[AsyncMethodBuilder(typeof(TrimSafeBuilder))]
	async Task Announce(PlayInfoEventArgs e)
	{
		try
		{
			TimeSpan? length = null;
			for (int i = 0; i < 10; i++)
			{
				length = e.PlayResource.SongInfo?.Length ?? player.Length;
				if (length.HasValue && length.Value > TimeSpan.Zero) break;
				await Task.Delay(500);
			}
			var link = e.SourceLink ?? resolver.RestoreLink(e.ResourceData);
			var name = (e.ResourceData.ResourceTitle ?? "Unknown").Replace('[', '(').Replace(']', ')');
			var text = "► " + (string.IsNullOrEmpty(link) ? name : "[url=" + link + "]" + name + "[/url]");
			if (length.HasValue && length.Value > TimeSpan.Zero)
				text += " [" + length.Value.ToString(length.Value.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss") + "]";
			var header = ts.SendChannelMessage(InfoHeader);
			var info = ts.SendChannelMessage(text);
			await header;
			await info;
		}
		catch (Exception ex)
		{
			NLog.LogManager.GetLogger("TS3AudioBot.YtpPlugin").Warn(ex, "song info message failed");
		}
	}
}

// The bot's bundled runtime is trimmed: AsyncTaskMethodBuilder.AwaitOnCompleted is missing.
// This builder only uses the members that are still there.
struct TrimSafeBuilder
{
	AsyncTaskMethodBuilder inner;
	public static TrimSafeBuilder Create() => new TrimSafeBuilder { inner = AsyncTaskMethodBuilder.Create() };
	public Task Task => inner.Task;
	public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine => inner.Start(ref stateMachine);
	public void SetStateMachine(IAsyncStateMachine stateMachine) => inner.SetStateMachine(stateMachine);
	public void SetResult() => inner.SetResult();
	public void SetException(Exception exception) => inner.SetException(exception);
	public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
		where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine
		=> throw new NotSupportedException();
	public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
		where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine
		=> inner.AwaitUnsafeOnCompleted(ref awaiter, ref stateMachine);
}
