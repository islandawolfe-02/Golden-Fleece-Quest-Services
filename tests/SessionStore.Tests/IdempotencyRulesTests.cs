using Academy.Shared;
using Xunit;

namespace Academy.SessionStore.Tests;

/// <summary>
/// Step 10: the small pure rules behind the Idempotency-Key (ADR-0007): which keys are allowed, what the request
/// fingerprint is, and when a stored key is too old. No I/O and no clock; expected values are written by hand.
/// </summary>
public class IdempotencyRulesTests
{
    // The SHA-256 of the text "move:east", computed once outside the code under test (sha256sum).
    private const string moveEastHash = "94889f4f28d11ccc9288277c2d3b09d657421e81393d142e38b902699d853cbd";

    private static readonly DateTime createdAt = new(2026, 11, 29, 8, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("click-1", true)]
    [InlineData("A.b_c-9", true)]
    [InlineData("k", true)]
    [InlineData("", false)]
    [InlineData("has space", false)]
    [InlineData("comma,separated", false)]
    [InlineData("new\nline", false)]
    [InlineData("trailing\n", false)]
    public void Key_is_valid_only_with_safe_characters(string key, bool expected)
    {
        Assert.Equal(expected, IdempotencyRules.IsValidKey(key));
    }

    [Fact]
    public void Key_of_64_characters_is_valid_and_of_65_is_not()
    {
        Assert.True(IdempotencyRules.IsValidKey(new string('k', 64)));
        Assert.False(IdempotencyRules.IsValidKey(new string('k', 65)));
    }

    [Fact]
    public void Null_key_is_not_valid()
    {
        Assert.False(IdempotencyRules.IsValidKey(null));
    }

    [Fact]
    public void Request_fingerprint_is_the_type_and_the_direction()
    {
        Assert.Equal("move:east", IdempotencyRules.CanonicalBody("move", "east"));
    }

    [Fact]
    public void Hash_is_the_lowercase_hex_sha256_of_the_text()
    {
        Assert.Equal(moveEastHash, IdempotencyRules.HashBody("move:east"));
    }

    [Theory]
    [InlineData(moveEastHash, true)]
    [InlineData("94889F4F28D11CCC9288277C2D3B09D657421E81393D142E38B902699D853CBD", false)]
    [InlineData("abc", false)]
    [InlineData("", false)]
    public void Hash_is_valid_only_as_64_lowercase_hex_characters(string hash, bool expected)
    {
        Assert.Equal(expected, IdempotencyRules.IsValidHash(hash));
    }

    [Fact]
    public void Key_stored_exactly_24_hours_ago_is_still_valid()
    {
        Assert.False(IdempotencyRules.IsExpired(createdAt, createdAt.AddHours(24)));
    }

    [Fact]
    public void Key_stored_24_hours_and_one_tick_ago_is_expired()
    {
        Assert.True(IdempotencyRules.IsExpired(createdAt, createdAt.AddHours(24).AddTicks(1)));
    }

    [Fact]
    public void Cutoff_is_24_hours_before_now()
    {
        Assert.Equal(createdAt, IdempotencyRules.ExpiryCutoff(createdAt.AddHours(24)));
    }

    // A valid record: the 64-character hash of "move:east" and an accepted-move answer that is JSON.
    private static IdempotencyRecord Record(int status = 200, string body = """{"sessionId":"s1"}""")
    {
        return new IdempotencyRecord("click-1", moveEastHash, status, body);
    }

    [Fact]
    public void Record_with_status_200_and_a_json_body_is_valid()
    {
        Assert.True(IdempotencyRules.IsValidRecord(Record()));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(201)]
    [InlineData(409)]
    [InlineData(412)]
    [InlineData(500)]
    public void Record_with_any_status_but_200_is_not_valid(int status)
    {
        // Only an accepted move is ever stored (a rejection writes nothing, ADR-0007).
        Assert.False(IdempotencyRules.IsValidRecord(Record(status)));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"half\":")]
    [InlineData("{} trailing")]
    public void Record_whose_body_is_not_json_is_not_valid(string body)
    {
        Assert.False(IdempotencyRules.IsValidRecord(Record(body: body)));
    }

    [Theory]
    [InlineData("123")]
    [InlineData("\"text\"")]
    [InlineData("[1,2]")]
    [InlineData("null")]
    [InlineData("true")]
    public void Record_whose_body_is_json_but_not_an_object_is_not_valid(string body)
    {
        // A stored answer is a session envelope, which is always a JSON object; a number, text, list, null or boolean is not one.
        Assert.False(IdempotencyRules.IsValidRecord(Record(body: body)));
    }

    [Theory]
    [InlineData(16384, true)]
    [InlineData(16385, false)]
    public void A_stored_answer_may_be_16_KiB_and_no_more(int totalLength, bool expected)
    {
        // Arrange (step 20, a boundary the first tests missed): a JSON object padded with spaces to exactly this many characters.
        var padding = new string(' ', totalLength - "{}".Length);
        var body = "{}" + padding;

        // Act and Assert
        Assert.Equal(expected, IdempotencyRules.IsValidRecord(Record(body: body)));
    }

    [Fact]
    public void Fingerprint_is_the_move_only_so_If_Match_cannot_change_it()
    {
        // The canonical text has the type and the direction and nothing else; the same move always has the same hash.
        Assert.Equal("move:east", IdempotencyRules.CanonicalBody("move", "east"));
        Assert.Equal(moveEastHash, IdempotencyRules.HashBody(IdempotencyRules.CanonicalBody("move", "east")));
    }
}
