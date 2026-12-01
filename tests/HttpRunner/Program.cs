using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using static FixtureSupport;

// HTTP integration tests: routing, JSON parsing, dependency injection, the real rule library and the
// SQLite store, through a real local Kestrel process. Run with run.py (it supplies BASE_URL).

var client = SecureHttpClient.Create(); // P5 owned: ADR 0019 (was: CreateClient()), the secure channel is in front of the client

// --- Supplied accepted flow ---------------------------------------------------------------------
var created = await client.PostAsJsonAsync("/api/sessions", new { boardId = "reference" });
Check((int)created.StatusCode == 201, "create returns 201");
var session = await ReadJsonAsync(created);
var id = session["sessionId"]!.GetValue<string>();
Check(JsonNode.DeepEquals(session["state"], FixtureState("F01")), "created state equals F01");

var east = await MoveAsync(client, id, "east");
Check((int)east.StatusCode == 200, "legal East returns 200");
var confirmed = await ReadJsonAsync(east);
Check(confirmed["state"]!["position"]!["x"]!.GetValue<int>() == 1, "East moves to x=1");
Check(confirmed["state"]!["movesRemaining"]!.GetValue<int>() == 5, "East leaves five moves");
Check(JsonNode.DeepEquals(confirmed, await GetSessionAsync(client, id)), "subsequent GET equals the confirmed envelope");

// --- Rejected flow ------------------------------------------------------------------------------
// >>> W5.06 owned: domain rejection and malformed JSON assertions
// South after East hits the centre wall: 409 ILLEGAL_ACTION and nothing stored changes.
var south = await MoveAsync(client, id, "south");
Check((int)south.StatusCode == 409, "South into the wall returns 409");
CheckError(await ReadJsonAsync(south), "ILLEGAL_ACTION", "South into the wall");
Check(JsonNode.DeepEquals(confirmed, await GetSessionAsync(client, id)), "GET after the wall equals the confirmed envelope");

// Raw "{" cannot be produced by serialising an object, so StringContent is used.
var malformed = await client.PostAsync($"/api/sessions/{id}/actions",
    new StringContent("{", Encoding.UTF8, "application/json"));
Check((int)malformed.StatusCode == 400, "malformed JSON returns 400");
CheckError(await ReadJsonAsync(malformed), "INVALID_REQUEST", "malformed JSON");
Check(JsonNode.DeepEquals(confirmed, await GetSessionAsync(client, id)), "GET after malformed JSON equals the confirmed envelope");

// Independently chosen case: a well-formed body with an unknown direction is input, not a rule: 400.
var unknown = await MoveAsync(client, id, "up");
Check((int)unknown.StatusCode == 400, "unknown direction 'up' returns 400");
CheckError(await ReadJsonAsync(unknown), "INVALID_REQUEST", "unknown direction");
Check(JsonNode.DeepEquals(confirmed, await GetSessionAsync(client, id)), "GET after the unknown direction is unchanged");
// <<< W5.06 owned

// --- Supplied atomic save check (only when the host runs with TRAINING_FAILURES=1) ---------------
if (Environment.GetEnvironmentVariable("TRAINING_FAILURES") == "1")
{
    var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{id}/actions")
    {
        Content = JsonContent.Create(new { type = "move", direction = "east" }),
    };
    request.Headers.Add("X-Training-Failure", "after-write");
    var failed = await client.SendAsync(request);
    Check((int)failed.StatusCode == 500, "after-write failure returns 500");
    CheckError(await ReadJsonAsync(failed), "SAVE_FAILED", "after-write failure");
    Check(JsonNode.DeepEquals(confirmed, await GetSessionAsync(client, id)), "GET after SAVE_FAILED keeps every confirmed field");
}

// >>> P5 owned: O7, step 8: New game on the random 7 by 7 board (the seed is random here, so only what every seed gives is checked)
var randomCreated = await client.PostAsJsonAsync("/api/sessions", new { boardId = "random-7x7" });
Check((int)randomCreated.StatusCode == 201, "create random-7x7 returns 201");
var randomSession = await ReadJsonAsync(randomCreated);
var randomId = randomSession["sessionId"]!.GetValue<string>();
Check(randomSession["board"]!["walls"]!.AsArray().Count == 10, "random board has 10 walls");
Check(randomSession["board"]!["treasures"]!.AsArray().Count == 3, "random board has 3 treasures");
Check(!randomSession.AsObject().ContainsKey("seed"), "the created session does not show the seed");
Check(JsonNode.DeepEquals(randomSession, await GetSessionAsync(client, randomId)), "GET equals the created random session");

var noSuchBoard = await client.PostAsJsonAsync("/api/sessions", new { boardId = "no-such-board" });
Check((int)noSuchBoard.StatusCode == 404, "unknown board id returns 404");
CheckError(await ReadJsonAsync(noSuchBoard), "NOT_FOUND", "unknown board id");
// <<< P5 owned

// >>> P5 owned: O15, a move sent twice with the same Idempotency-Key (a double click) is applied once and answered the same way
var keyedCreated = await client.PostAsJsonAsync("/api/sessions", new { boardId = "reference" });
var keyedId = (await ReadJsonAsync(keyedCreated))["sessionId"]!.GetValue<string>();
const string doubleClickKey = "runner-double-click-1";

var firstKeyed = await SendKeyedEastAsync(client, keyedId, doubleClickKey);
var firstKeyedText = await firstKeyed.Content.ReadAsStringAsync();
Check((int)firstKeyed.StatusCode == 200, "keyed East returns 200");
Check(!firstKeyed.Headers.Contains("Idempotent-Replayed"), "the first keyed answer is not marked as a replay");

var secondKeyed = await SendKeyedEastAsync(client, keyedId, doubleClickKey);
var secondKeyedText = await secondKeyed.Content.ReadAsStringAsync();
Check((int)secondKeyed.StatusCode == 200, "the same key again returns 200");
Check(secondKeyed.Headers.TryGetValues("Idempotent-Replayed", out var replayed) && replayed.Single() == "true", "the second answer carries Idempotent-Replayed: true");
Check(secondKeyedText == firstKeyedText, "the replay is the original answer, byte for byte");

// Independent read: one East only, so x is 1 and five of six moves remain (a second move would leave four).
var keyedStored = await GetSessionAsync(client, keyedId);
Check(keyedStored["state"]!["position"]!["x"]!.GetValue<int>() == 1, "after the double click the position is x=1");
Check(keyedStored["state"]!["movesRemaining"]!.GetValue<int>() == 5, "after the double click exactly one move is applied");
Check(JsonNode.DeepEquals(JsonNode.Parse(firstKeyedText), keyedStored), "the replayed answer equals an independent GET");

static Task<HttpResponseMessage> SendKeyedEastAsync(HttpClient httpClient, string sessionId, string key)
{
    var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sessions/{sessionId}/actions")
    {
        Content = JsonContent.Create(new { type = "move", direction = "east" }),
    };
    request.Headers.Add("Idempotency-Key", key);
    return httpClient.SendAsync(request);
}
// <<< P5 owned

Console.WriteLine($"PASS HTTP integration tests (session {id})");
return 0;
