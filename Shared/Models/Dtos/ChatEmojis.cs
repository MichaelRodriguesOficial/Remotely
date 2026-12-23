namespace Monitaris.Shared.Models.Dtos;

/// <summary>
/// Emojis do chat, em grupos, para o painel, o app do usuário e o visualizador
/// (cópia em Server/wwwroot/src/ChatPanel.ts, conferida por WireContractTests).
/// </summary>
public static class ChatEmojis
{
    public static readonly IReadOnlyList<(string Name, string Icon, string[] Emojis)> Groups =
    [
        ("Rostos", "😀", ["😀", "😃", "😄", "😁", "😆", "😅", "😂", "🤣", "😊", "🙂", "😉", "😍", "😘", "😎", "🤓", "🤔", "🤨", "😐", "😑", "🙄", "😏", "😬", "😴", "😌", "😕", "🙁", "😟", "😢", "😭", "😤", "😡", "🤯", "😳", "😱", "🥲", "🥳", "🤗", "🤝", "🫡", "😇"]),
        ("Gestos", "👍", ["👍", "👎", "👌", "✌️", "🤞", "🙏", "👏", "🙌", "👋", "✋", "👉", "👈", "👆", "👇", "💪", "🫶", "❤️", "💙", "💚", "💜", "🔥", "✨", "⭐", "💯", "✅", "❌", "⚠️", "❓", "❗", "💡"]),
        ("TI", "💻", ["💻", "🖥️", "⌨️", "🖱️", "🖨️", "📱", "📞", "☎️", "🔌", "🔋", "💾", "📀", "🧰", "🛠️", "🔧", "🔨", "⚙️", "🔒", "🔓", "🔑", "🛡️", "🌐", "📶", "📡", "🐛", "🚀", "📦", "🗑️", "♻️", "⏳"]),
        ("Trabalho", "📄", ["📄", "📃", "📑", "📊", "📈", "📉", "📋", "📌", "📎", "🖇️", "📁", "📂", "🗂️", "📅", "🗓️", "⏰", "⏱️", "✉️", "📧", "📨", "📝", "✏️", "🖊️", "🔍", "💬", "🗨️", "☕", "🍕", "🎉", "🏁"])
    ];
}
