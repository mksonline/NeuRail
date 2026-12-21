using NeuRail.Core.Data;
using NeuRail.Web.Client.Editor;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>The Chat tab's conversation: its id, a new chat and a remembered chat reopened (R2.7).</summary>
public sealed class ChatConversationTests
{
    [Fact]
    public void Clear_ForgetsTheTurnsAndStartsANewId()
    {
        var conversation = new ChatConversation();
        conversation.Add(new ChatEntry("Hi?", "chat", new Answer("Hello.", []), null));
        var before = conversation.Id;

        conversation.Clear();

        Assert.Empty(conversation.Entries);
        Assert.NotEqual(before, conversation.Id);
    }

    [Fact]
    public void Restore_TakesTheRememberedIdAndTurns()
    {
        var conversation = new ChatConversation();
        conversation.Add(new ChatEntry("Unsaved?", null, null, "No answer."));
        var id = Guid.NewGuid();

        conversation.Restore(id, [new ChatEntry("Hi?", "chat", new Answer("Hello.", []), null)]);

        Assert.Equal(id, conversation.Id);
        Assert.Equal("Hi?", Assert.Single(conversation.Entries).Question);
        Assert.Equal("Hello.", Assert.Single(conversation.History).Answer);
    }
}
