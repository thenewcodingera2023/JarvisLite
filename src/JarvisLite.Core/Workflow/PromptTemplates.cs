namespace JarvisLite.Core.Workflow;

/// <summary>
/// Pure prompt builders for the Claude-routed workflow commands. These produce the text that gets
/// pasted (never auto-sent) into the active Claude window. Strong, grounded templates; the three
/// thinking-partner templates match the brief verbatim.
/// </summary>
public static class PromptTemplates
{
    // --- Thinking partner ---

    public static string ThinkThrough(string problem) =>
        "You are my thinking partner. Help me reason through the following problem. Start by restating " +
        "the problem, then identify assumptions, constraints, possible paths, tradeoffs, and a recommended " +
        "next move. Keep it grounded and do not overcomplicate." + Nl +
        "Problem:" + Nl + problem.Trim();

    public static string PushBack(string idea) =>
        "Push back on the following idea. Do not be agreeable. Identify weak assumptions, hidden costs, " +
        "counterexamples, and failure modes. Then propose a stronger revised version if one exists." + Nl +
        "Idea:" + Nl + idea.Trim();

    public static string BlindSpot(string decision) =>
        "Identify blind spots in the following decision. Focus on missing information, second-order effects, " +
        "opportunity costs, execution risks, and what would change your mind." + Nl +
        "Decision:" + Nl + decision.Trim();

    public static string Steelman(string idea) =>
        "Steelman the following idea. Construct the strongest, most charitable version of the argument — the " +
        "best case a thoughtful proponent would make — then note the single condition under which it holds." + Nl +
        "Idea:" + Nl + idea.Trim();

    // --- Communication drafting ---

    public static string ToneCheck(string text) =>
        "Review the tone of the following message. Tell me how it is likely to land, flag anything that reads " +
        "as harsh, passive-aggressive, or unclear, and provide a revised version that keeps my intent but " +
        "improves the tone. Keep my voice; do not over-soften." + Nl +
        "Message:" + Nl + text.Trim();

    public static string DraftReply(string topic, string? emailContext) =>
        "Draft a reply to the email below about \"" + topic.Trim() + "\". Match a professional but warm tone, " +
        "be concise, and make the next step explicit. Give me the draft only — do not send anything." + Nl +
        "Email context:" + Nl +
        (string.IsNullOrWhiteSpace(emailContext)
            ? "(no email captured — paste the email you are replying to above this line)"
            : emailContext!.Trim());

    public static string WriteMessage(string recipient, string content) =>
        "Draft a message to " + recipient.Trim() + " conveying the following. Keep it natural and concise, " +
        "match a friendly-professional tone, and give me the draft only — do not send anything." + Nl +
        "What to say:" + Nl + content.Trim();

    // --- Clipboard surgery (Claude-routed) ---

    public static string Summarize(string clipboard) =>
        "Summarize the text below. Lead with a one-sentence takeaway, then 3–5 tight bullet points. " +
        "Preserve concrete facts and numbers; drop filler." + Nl +
        "Text:" + Nl + clipboard.Trim();

    public static string Translate(string language, string clipboard) =>
        "Translate the text below into " + language.Trim() + ". Preserve meaning, tone, and formatting; " +
        "keep proper nouns and technical terms intact. Output the translation only." + Nl +
        "Text:" + Nl + clipboard.Trim();

    public static string Rewrite(string clipboard) =>
        "Rewrite the text below to be clearer, tighter, and well-structured while preserving the meaning and " +
        "my intent. Fix grammar and flow; do not add new claims. Output the rewritten text only." + Nl +
        "Text:" + Nl + clipboard.Trim();

    private static readonly string Nl = Environment.NewLine + Environment.NewLine;
}
