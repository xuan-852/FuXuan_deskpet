using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class RuntimeInputSimulatorTests
{
    [TestCase("@@SIM:m0:grab:lift")]
    [TestCase("@@INPUT:m3:walk:left")]
    public void SimulationPrefixesAreConsumedWithoutDispatchOutsideTestMode(string command)
    {
        const string dataRootVariable = "FU_XUAN_DATA";
        string previous = Environment.GetEnvironmentVariable(dataRootVariable);
        string root = Path.Combine(Path.GetTempPath(), "fuxuan_input_gate_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Environment.SetEnvironmentVariable(dataRootVariable, root);
            Assert.That(ChatManager.IsTestMode, Is.False);
            LogAssert.Expect(LogType.Warning, "[TestInbox] 模拟输入已忽略：仅测试模式允许 @@sim/@@input");
            Assert.That(RuntimeInputSimulator.TryHandle(command), Is.True);
        }
        finally
        {
            Environment.SetEnvironmentVariable(dataRootVariable, previous);
            Directory.Delete(root);
        }
    }
}
