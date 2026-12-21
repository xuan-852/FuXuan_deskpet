using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;

public sealed class DailyOllamaTests
{
    private static string Call(string method, params object[] args) =>
        (string)typeof(LocalLLMClient).GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, args);

    [Test]
    public void CpuChatIsBoundedAndPreservesMessage()
    {
        var messages = new List<LocalLLMClient.ChatMessage> {
            new LocalLLMClient.ChatMessage { role = "user", content = "你好\n第二行" }
        };
        string body = Call("BuildCpuRequest", messages, .25f, 120, "qwen3:8b");
        StringAssert.Contains("\"num_gpu\":0", body);
        StringAssert.Contains("\"num_predict\":120", body);
        StringAssert.Contains("\"stream\":false", body);
        StringAssert.Contains("你好\\n第二行", body);
    }

    [Test]
    public void OnlyAcceptFinishedAssistantReply()
    {
        const string reply = "{\"done\":true,\"message\":{\"role\":\"assistant\",\"content\":\"好\",\"thinking\":\"hidden\"}}";
        Assert.AreEqual("好", Call("ExtractCpuContent", reply));
        Assert.IsNull(Call("ExtractCpuContent", reply.Replace("true", "false")));
        Assert.IsNull(Call("ExtractCpuContent", reply.Replace("assistant", "user")));
        Assert.IsNull(Call("ExtractCpuContent", "{}"));
    }
}
