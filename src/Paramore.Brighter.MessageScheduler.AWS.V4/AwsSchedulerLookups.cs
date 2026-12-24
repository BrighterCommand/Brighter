#region Licence
/* The MIT License (MIT)
Copyright © 2026 Stuart Lang

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */
#endregion

using System.Collections.Concurrent;

namespace Paramore.Brighter.MessageScheduler.AWS.V4;

// What one connection has learnt about its topics, queues and schedule groups. Topic ARNs, queue URLs and checked
// groups are kept for good; a topic that was not found is looked for again a minute later.
internal sealed class AwsSchedulerLookups
{
    private static readonly TimeSpan s_noTopicExpiry = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, string> _topicArns = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _noTopicUntil = new();
    private readonly ConcurrentDictionary<string, string> _queueUrls = new();
    private readonly ConcurrentDictionary<string, bool> _checkedGroups = new();

    public bool TryGetTopicArn(string topicName, DateTimeOffset now, out string? topicArn)
    {
        if (_topicArns.TryGetValue(topicName, out var arn))
        {
            topicArn = arn;
            return true;
        }

        topicArn = null;
        return _noTopicUntil.TryGetValue(topicName, out var until) && now < until;
    }

    public void FoundTopic(string topicName, string topicArn)
    {
        _topicArns[topicName] = topicArn;
        _noTopicUntil.TryRemove(topicName, out _);
    }

    public void FoundNoTopic(string topicName, DateTimeOffset now)
    {
        if (!_topicArns.ContainsKey(topicName))
        {
            _noTopicUntil[topicName] = now + s_noTopicExpiry;
        }
    }

    public bool TryGetQueueUrl(string queueName, out string? queueUrl)
    {
        var found = _queueUrls.TryGetValue(queueName, out var url);
        queueUrl = url;
        return found;
    }

    public void FoundQueue(string queueName, string queueUrl) => _queueUrls[queueName] = queueUrl;

    public bool HasCheckedGroup(string groupName) => _checkedGroups.ContainsKey(groupName);

    public void CheckedGroup(string groupName) => _checkedGroups[groupName] = true;
}
