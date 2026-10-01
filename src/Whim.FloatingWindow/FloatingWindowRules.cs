using System;
using System.Collections.Generic;
using System.Text;

namespace Whim.FloatingWindow;

/// <summary>
/// A rule which floats every window matching a window class and title.
/// </summary>
/// <remarks>
/// Handles don't survive a restart, so a floating window has to be remembered by something which
/// does. Window class alone is too coarse - it would float every window of the application - and
/// the title alone can change under the user, so a rule is the pair.
/// </remarks>
/// <param name="WindowClass">The window class, e.g. <c>Chrome_WidgetWin_1</c>.</param>
/// <param name="Title">The exact window title.</param>
public sealed record FloatingWindowRule(string WindowClass, string Title)
{
	/// <summary>
	/// Whether <paramref name="window"/> is the window this rule describes.
	/// </summary>
	/// <param name="window"></param>
	/// <returns></returns>
	public bool Matches(IWindow window) =>
		string.Equals(window.WindowClass, WindowClass, StringComparison.OrdinalIgnoreCase)
		&& string.Equals(window.Title, Title, StringComparison.Ordinal);

	/// <inheritdoc />
	public override string ToString() => $"{WindowClass}: {Title}";
}

/// <summary>
/// Reads and writes <see cref="FloatingWindowRule"/> lists to a small YAML file, so that the user
/// can see which windows are floating and edit the list by hand.
/// </summary>
/// <remarks>
/// This deliberately does not go through <c>Whim.Yaml</c>: the file lives beside the config rather
/// than inside it, and pulling the YAML plugin in as a dependency of the floating window plugin
/// would invert the layering. The format is fixed and written by this class, so a minimal parser
/// is enough - the one thing it has to get right is quoting, since window titles routinely contain
/// colons and quotes.
/// </remarks>
internal static class FloatingWindowRuleSerializer
{
	/// <summary>
	/// The name of the file inside the Whim directory.
	/// </summary>
	public const string FileName = "floating_windows.yaml";

	private const string WindowClassKey = "window_class";
	private const string TitleKey = "title";

	/// <summary>
	/// Serializes <paramref name="rules"/> to YAML.
	/// </summary>
	/// <param name="rules"></param>
	/// <returns></returns>
	public static string Serialize(IEnumerable<FloatingWindowRule> rules)
	{
		StringBuilder sb = new();
		sb.AppendLine("# Windows which float instead of being laid out by the workspace's engine.");
		sb.AppendLine("# Edited by hand: Whim reads this file on startup and rewrites it when the");
		sb.AppendLine("# floating list changes. A rule matches one window class and one exact title.");
		sb.AppendLine("floating_windows:");

		foreach (FloatingWindowRule rule in rules)
		{
			sb.Append("  - ").Append(WindowClassKey).Append(": ").Append(Quote(rule.WindowClass)).AppendLine();
			sb.Append("    ").Append(TitleKey).Append(": ").Append(Quote(rule.Title)).AppendLine();
		}

		return sb.ToString();
	}

	/// <summary>
	/// Parses the YAML written by <see cref="Serialize"/>. Anything it doesn't understand is
	/// skipped rather than throwing, because the user is allowed to edit this file.
	/// </summary>
	/// <param name="yaml"></param>
	/// <returns></returns>
	public static IReadOnlyList<FloatingWindowRule> Deserialize(string yaml)
	{
		List<FloatingWindowRule> rules = [];
		string? windowClass = null;
		string? title = null;

		foreach (string rawLine in yaml.Split('\n'))
		{
			string line = rawLine.Trim();

			// "- window_class: Foo" opens a new rule; the "title: Bar" on the next line fills it in.
			// Both forms are handled here, because the title line is indented and has no dash.
			bool startsRule = line.StartsWith('-');
			string content = startsRule ? line.TrimStart('-').Trim() : line;

			if (content.StartsWith(WindowClassKey, StringComparison.Ordinal))
			{
				if (startsRule)
				{
					AddCurrent(rules, ref windowClass, ref title);
				}

				windowClass = Unquote(Value(content, WindowClassKey));
			}
			else if (content.StartsWith(TitleKey, StringComparison.Ordinal))
			{
				title = Unquote(Value(content, TitleKey));
			}
		}

		AddCurrent(rules, ref windowClass, ref title);
		return rules;
	}

	/// <summary>
	/// The value after <c>key:</c> in a line which begins with that key.
	/// </summary>
	private static string Value(string content, string key)
	{
		string rest = content[key.Length..].Trim();
		return rest.StartsWith(':') ? rest[1..].Trim() : rest;
	}

	private static void AddCurrent(List<FloatingWindowRule> rules, ref string? windowClass, ref string? title)
	{
		if (!string.IsNullOrEmpty(windowClass) && title is not null)
		{
			rules.Add(new FloatingWindowRule(windowClass, title));
		}

		windowClass = null;
		title = null;
	}

	private static string Quote(string value)
	{
		string escaped = value
			.Replace("\\", "\\\\", StringComparison.Ordinal)
			.Replace("\"", "\\\"", StringComparison.Ordinal)
			.Replace("\n", "\\n", StringComparison.Ordinal)
			.Replace("\r", string.Empty, StringComparison.Ordinal);

		return $"\"{escaped}\"";
	}

	private static string Unquote(string value)
	{
		if (value.Length < 2 || !value.StartsWith('"') || !value.EndsWith('"'))
		{
			return value;
		}

		string inner = value[1..^1];
		StringBuilder sb = new(inner.Length);
		for (int idx = 0; idx < inner.Length; idx++)
		{
			if (inner[idx] == '\\' && idx + 1 < inner.Length)
			{
				idx++;
				sb.Append(
					inner[idx] switch
					{
						'n' => '\n',
						var other => other,
					}
				);
			}
			else
			{
				sb.Append(inner[idx]);
			}
		}

		return sb.ToString();
	}
}
