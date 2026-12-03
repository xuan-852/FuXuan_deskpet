using System;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

public sealed class Phase2MemoryTests
{
    private static JObject Merge(string original, string local, string bridge)
    {
        Type type = typeof(PetMemory).Assembly.GetType("BridgeMemorySync", throwOnError: true);
        MethodInfo method = type.GetMethod("Merge", BindingFlags.Static | BindingFlags.NonPublic);
        return (JObject)method.Invoke(null, new object[]
        {
            JObject.Parse(original), JObject.Parse(local), JObject.Parse(bridge)
        });
    }

    [Test]
    public void BrowserDeletionWinsOverPendingNativeUpdateWithoutLosingNewEntry()
    {
        JObject result = Merge(
            @"{entries:[{id:'deleted',summary:'original'},{id:'kept',summary:'original'}]}",
            @"{entries:[{id:'deleted',summary:'changed locally'},{id:'kept',summary:'original'},{id:'new',summary:'new'}]}",
            @"{entries:[{id:'kept',summary:'edited from the frontend'}]}");
        Assert.That((string)result["entries"][0]["summary"], Is.EqualTo("edited from the frontend"));
        Assert.That((string)result["entries"][1]["id"], Is.EqualTo("new"));
        Assert.That(((JArray)result["entries"]).Count, Is.EqualTo(2));
    }

    [Test]
    public void UncontendedNativeWriteRetainsForeignMetadata()
    {
        JObject result = Merge(
            @"{entries:[],conversationSummary:''}",
            @"{entries:[{id:'new'}],conversationSummary:'local summary'}",
            @"{entries:[],conversationSummary:'',revisionMarker:'server-owned'}");
        Assert.That((string)result["entries"][0]["id"], Is.EqualTo("new"));
        Assert.That((string)result["conversationSummary"], Is.EqualTo("local summary"));
        Assert.That((string)result["revisionMarker"], Is.EqualTo("server-owned"));
    }
}
