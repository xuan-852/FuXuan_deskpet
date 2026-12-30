using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class ReminderStatePublicationTests
{
    private GameObject _host;
    private ReminderManager _manager;
    private string _path;
    private int _added, _done, _changed;
    private const string SaveWarning = "[ReminderManager] 保存失败，未提交此次变更。";

    private void SetPath(string path)
    {
        typeof(ReminderManager).GetField("_filePath", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_manager, path);
    }

    private void Poll(DateTime at, Action<ReminderManager.Reminder> deliver)
    {
        Invoke("ProcessDueReminders", at, deliver);
    }

    [SetUp]
    public void SetUp()
    {
        _added = _done = _changed = 0;
        _host = new GameObject("reminder-state-publication-test");
        _host.SetActive(false);
        _manager = _host.AddComponent<ReminderManager>();
        _path = Path.Combine(Path.GetTempPath(), "fuxuan-reminder-" + Guid.NewGuid().ToString("N") + ".json");
        SetPath(_path);
        _manager.OnReminderAdded += _ => _added++;
        _manager.OnReminderDone += _ => _done++;
        _manager.OnDataChanged += reminders =>
        {
            _changed++;
            var saved = JsonUtility.FromJson<ReminderManager.ReminderList>(File.ReadAllText(_path));
            Assert.AreEqual(reminders.Count, saved.reminders.Count);
            Assert.AreEqual(_manager.PendingCount, saved.reminders.FindAll(r => !r.done).Count);
        };
    }

    [TearDown]
    public void TearDown()
    {
        UnityEngine.Object.DestroyImmediate(_host);
        if (File.Exists(_path)) File.Delete(_path);
        if (File.Exists(_path + ".bak")) File.Delete(_path + ".bak");
    }

    private void Invoke(string method, params object[] args)
    {
        typeof(ReminderManager).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(_manager, args);
    }

    [Test]
    public void CrudPublishesOncePerSuccessfulMutationAfterSaving()
    {
        var reminder = _manager.AddReminder("isolated", DateTime.Now.AddDays(1));
        Assert.AreEqual(1, _added);
        Assert.AreEqual(1, _changed);
        Assert.IsTrue(_manager.MarkDone(reminder.id));
        Assert.AreEqual(1, _done);
        Assert.AreEqual(2, _changed);
        Assert.IsTrue(_manager.DeleteReminder(reminder.id));
        Assert.AreEqual(3, _changed);
        Assert.IsFalse(_manager.DeleteReminder(reminder.id));
        Assert.AreEqual(3, _changed);
    }

    [Test]
    public void MissedRemindersPublishOneSavedBatchWithoutDelivery()
    {
        _manager.AddReminder("missed-one", DateTime.Now.AddHours(-1));
        _manager.AddReminder("missed-two", DateTime.Now.AddHours(-2));
        _changed = 0;
        Invoke("CheckDueReminders");
        Assert.AreEqual(2, _done);
        Assert.AreEqual(1, _changed);
        Assert.AreEqual(0, _manager.PendingCount);
        Invoke("CheckDueReminders");
        Assert.AreEqual(1, _changed);
    }

    [TestCase(null)]
    [TestCase("daily")]
    [TestCase("weekday")]
    [TestCase("weekly")]
    public void CompletingOccurrencePublishesSavedStateWithoutSendingNotifications(string recurring)
    {
        DateTime due = DateTime.Now;
        var reminder = _manager.AddReminder("occurrence", due, recurring);
        _changed = 0;
        int deliveries = 0;
        Poll(due, r =>
        {
            deliveries++;
            var journal = JsonUtility.FromJson<ReminderManager.ReminderList>(File.ReadAllText(_path));
            Assert.AreEqual(r.done, journal.reminders[0].done);
            Assert.AreEqual(r.remindAt, journal.reminders[0].remindAt);
        });
        Assert.AreEqual(1, deliveries);
        Assert.AreEqual(1, _changed);
        Assert.AreEqual(recurring == null ? 1 : 0, _done);
        Assert.AreEqual(recurring == null, reminder.done);
        if (recurring != null) Assert.Greater(DateTime.Parse(reminder.remindAt), due);
        var saved = JsonUtility.FromJson<ReminderManager.ReminderList>(File.ReadAllText(_path));
        Assert.AreEqual(reminder.remindAt, saved.reminders[0].remindAt);
    }

    [Test]
    public void WriteFailureRollsBackAllCrudAndSuppressesPublication()
    {
        var reminder = _manager.AddReminder("original", DateTime.Now.AddHours(1));
        string saved = File.ReadAllText(_path);
        SetPath(Path.Combine(_path, "blocked.json")); // _path is a file. No ACL changes.
        LogAssert.Expect(LogType.Warning, SaveWarning);
        Assert.IsNull(_manager.AddReminder("failed", DateTime.Now));
        Assert.IsFalse(_manager.MarkDone(reminder.id));
        Assert.IsFalse(_manager.DeleteReminder(reminder.id));
        Assert.AreEqual(0, _manager.DeletePendingRemindersContaining("original"));
        Assert.AreEqual(1, _manager.PendingCount);
        Assert.AreSame(reminder, _manager.GetPendingReminders()[0]);
        Assert.AreEqual(saved, File.ReadAllText(_path));
        Assert.AreEqual(1, _added);
        Assert.AreEqual(0, _done);
        Assert.AreEqual(1, _changed);
        SetPath(_path);
        Assert.IsTrue(_manager.DeleteReminder(reminder.id));
        Invoke("Load");
        Assert.AreEqual(0, _manager.PendingCount);
        Assert.AreEqual(2, _changed);
    }

    [Test]
    public void FailedDueCanRetryAfterReloadOnlyOnce()
    {
        DateTime now = DateTime.Now;
        var reminder = _manager.AddReminder("retry", now);
        int deliveries = 0;
        SetPath(Path.Combine(_path, "blocked.json"));
        LogAssert.Expect(LogType.Warning, SaveWarning);
        Poll(now, _ => deliveries++);
        Assert.AreEqual(0, deliveries);
        Assert.IsFalse(reminder.done);
        Assert.AreEqual(0, _done);
        Assert.AreEqual(1, _changed);
        SetPath(_path);
        Invoke("Load");
        Poll(now.AddSeconds(30), _ => deliveries++);
        Invoke("Load");
        Poll(now.AddSeconds(31), _ => deliveries++);
        Assert.AreEqual(1, deliveries);
        Assert.AreEqual(1, _done);
        Assert.AreEqual(2, _changed);
    }

    [Test]
    public void LateRetryWindowAppliesOnlyToPlainOneTimeReminders()
    {
        DateTime now = DateTime.Now;
        _manager.AddReminder("plain", now.AddSeconds(-55));
        _manager.AddReminder("action", now.AddSeconds(-10), action:
            new ReminderManager.ReminderAction { type = "local_tool", toolName = "not_a_tool" });
        _manager.AddReminder("daily", now.AddSeconds(-10), "daily");
        _manager.AddReminder("expired", now.AddSeconds(-65));
        var deliveries = new System.Collections.Generic.List<string>();
        Poll(now, r => deliveries.Add(r.text));
        CollectionAssert.AreEqual(new[] { "plain" }, deliveries);
        Assert.AreEqual(1, _manager.PendingCount);
        Assert.AreEqual("daily", _manager.GetPendingReminders()[0].text);
    }

    [Test]
    public void CancelDuringDeliverySuppressesAnotherDueItemInSameBatch()
    {
        DateTime now = DateTime.Now;
        _manager.AddReminder("first", now);
        var cancel = _manager.AddReminder("cancel", now);
        int deliveries = 0;
        Poll(now, r =>
        {
            deliveries++;
            Assert.AreEqual("first", r.text);
            Assert.IsTrue(_manager.DeleteReminder(cancel.id));
        });
        Invoke("Load");
        Poll(now, _ => deliveries++);
        Assert.AreEqual(1, deliveries);
        Assert.AreEqual(0, _manager.PendingCount);
    }

    [Test]
    public void FailedRecurringAndMissedBatchHaveNoVisibleTransition()
    {
        DateTime now = DateTime.Now;
        var recurring = _manager.AddReminder("repeat", now, "daily");
        var missed = _manager.AddReminder("late", now.AddHours(-1));
        string oldTime = recurring.remindAt;
        SetPath(Path.Combine(_path, "blocked.json"));
        LogAssert.Expect(LogType.Warning, SaveWarning);
        Poll(now, _ => Assert.Fail("No delivery before commit"));
        Assert.AreEqual(oldTime, recurring.remindAt);
        Assert.IsFalse(missed.done);
        Assert.AreEqual(0, _done);
        Assert.AreEqual(2, _changed);
    }
}
