#region Licence

/* The MIT License (MIT)
Copyright © 2026 Guilherme Appel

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

using System;
using System.Collections.Generic;
using Amazon.DynamoDBv2.DocumentModel;

namespace Paramore.Brighter.Outbox.DynamoDB.V4;

internal sealed class KeyTopicOutstandingCreatedTimeRangeExpression : TopicQueryKeyExpression
{
    private readonly DateTimeOffset _from;

    public KeyTopicOutstandingCreatedTimeRangeExpression(DateTimeOffset from)
    {
        _from = from;
        Expression.ExpressionStatement =
            "TopicShard = :v_TopicShard and OutstandingCreatedTime BETWEEN :v_From and :v_To";
    }

    public override Expression Generate(string topicName, DateTimeOffset createdBefore, int shard)
    {
        Expression.ExpressionAttributeValues = new Dictionary<string, DynamoDBEntry>(capacity: 3)
        {
            { ":v_TopicShard", $"{topicName}_{shard}" },
            { ":v_From", _from.Ticks },
            { ":v_To", createdBefore.Ticks - 1 }
        };

        return Expression;
    }
}
