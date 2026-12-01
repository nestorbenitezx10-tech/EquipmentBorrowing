using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EquipmentBorrowing.Application;
using EquipmentBorrowing.Desktop.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace EquipmentBorrowing.Tests;

public sealed class Lab6ApiIntegrationTests(Lab6ApiFixture fixture) : IClassFixture<Lab6ApiFixture>
{
    private HttpClient Api => fixture.Client ?? throw new InvalidOperationException("PostgreSQL is not configured.");
    private static DateOnly D => Lab6ApiFixture.TestDate;

    [Lab6PostgresFact(DisplayName = "TC6-U01 Catalog")]
    public async Task U01_Catalog_returns_seeded_items_and_empty_results()
    {
        await fixture.ResetSeededAsync();
        using (var response = await Api.GetAsync("/api/v1/equipment"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            Assert.Equal(new[] { "EQ-001", "EQ-002", "EQ-003", "EQ-004", "EQ-005", "EQ-006", "EQ-007" },
                json.RootElement.EnumerateArray().Select(x => x.GetProperty("equipmentCode").GetString()).ToArray());
            Assert.Equal("Camera", json.RootElement[0].GetProperty("name").GetString());
            Assert.False(json.RootElement[0].GetProperty("isAvailable").GetBoolean());
            Assert.True(json.RootElement[1].GetProperty("isAvailable").GetBoolean());
        }

        await fixture.ResetEmptyAsync();
        foreach (var path in new[] { "/api/v1/equipment", "/api/v1/students", "/api/v1/borrowings" })
        {
            using var response = await Api.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            Assert.Empty(json.RootElement.EnumerateArray());
        }
    }

    [Lab6PostgresFact(DisplayName = "TC6-U02 Available filtering")]
    public async Task U02_Available_filter_includes_only_available_items_and_handles_empty_catalog()
    {
        await fixture.ResetSeededAsync();
        using (var response = await Api.GetAsync("/api/v1/equipment?available=true"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            Assert.Equal(new[] { "EQ-002", "EQ-003", "EQ-006", "EQ-007" },
                json.RootElement.EnumerateArray().Select(x => x.GetProperty("equipmentCode").GetString()).ToArray());
        }

        await fixture.ExecuteSqlAsync("UPDATE \"Equipment\" SET \"IsAvailable\" = FALSE;");
        using var empty = await Api.GetAsync("/api/v1/equipment?available=true");
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        using var emptyJson = await JsonDocument.ParseAsync(await empty.Content.ReadAsStreamAsync());
        Assert.Empty(emptyJson.RootElement.EnumerateArray());
        Assert.Equal(7L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Equipment\";"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-U03 Single borrowing")]
    public async Task U03_Single_checkout_returns_location_and_persists_matching_state()
    {
        await fixture.ResetSeededAsync();
        using var response = await Api.PostAsJsonAsync("/api/v1/borrowings", new
        {
            studentId = "ST-400", equipmentId = "EQ-002", expectedReturnDate = D.AddDays(2)
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var id = json.RootElement.GetProperty("id").GetString()!;
        Assert.StartsWith("/api/v1/borrowings/", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Equal($"/api/v1/borrowings/{id}", response.Headers.Location!.OriginalString);
        Assert.Equal("ST-400", json.RootElement.GetProperty("studentId").GetString());
        Assert.Equal("EQ-002", json.RootElement.GetProperty("equipmentId").GetString());
        Assert.Equal(D, DateOnly.FromDateTime(json.RootElement.GetProperty("borrowedDate").GetDateTime()));
        Assert.Equal(D.AddDays(2), DateOnly.FromDateTime(json.RootElement.GetProperty("expectedReturnDate").GetDateTime()));
        Assert.Equal("Active", json.RootElement.GetProperty("status").GetString());
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\" WHERE \"Id\" = '" + id.Replace("'", "''") + "' AND \"StudentId\" = 'ST-400' AND \"EquipmentId\" = 'EQ-002';"));
        Assert.False(await fixture.ScalarAsync<bool>("SELECT \"IsAvailable\" FROM \"Equipment\" WHERE \"Id\" = 'EQ-002';"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-U04 Active borrowings")]
    public async Task U04_Active_list_contains_related_active_records_and_excludes_returned()
    {
        await fixture.ResetSeededAsync();
        using var response = await Api.GetAsync("/api/v1/borrowings?status=Active");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var records = json.RootElement.EnumerateArray().ToArray();
        Assert.Equal(new[] { "BR-100-A", "BR-300-A", "BR-300-B" }, records.Select(x => x.GetProperty("id").GetString()).ToArray());
        Assert.DoesNotContain(records, x => x.GetProperty("equipmentId").GetString() == "EQ-003");
        Assert.Equal("ST-100", records[0].GetProperty("studentNumber").GetString());
        Assert.Equal("Camera", records[0].GetProperty("equipmentName").GetString());
    }

    [Lab6PostgresFact(DisplayName = "TC6-U05 Return and history")]
    public async Task U05_Return_retains_identity_sets_date_and_rejects_repeat()
    {
        await fixture.ResetSeededAsync();
        using var returned = await Api.PostAsJsonAsync("/api/v1/borrowings/BR-100-A/return", new { });
        Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
        using var json = await JsonDocument.ParseAsync(await returned.Content.ReadAsStreamAsync());
        Assert.Equal("BR-100-A", json.RootElement.GetProperty("id").GetString());
        Assert.Equal("ST-100", json.RootElement.GetProperty("studentId").GetString());
        Assert.Equal("EQ-001", json.RootElement.GetProperty("equipmentId").GetString());
        Assert.Equal("Returned", json.RootElement.GetProperty("status").GetString());
        Assert.Equal(D, DateOnly.FromDateTime(json.RootElement.GetProperty("returnedDate").GetDateTime()));

        using var repeat = await Api.PostAsJsonAsync("/api/v1/borrowings/BR-100-A/return", new { });
        Assert.Equal(HttpStatusCode.Conflict, repeat.StatusCode);
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\" WHERE \"Id\" = 'BR-100-A' AND \"Status\" = 'Returned';"));
        Assert.True(await fixture.ScalarAsync<bool>("SELECT \"IsAvailable\" FROM \"Equipment\" WHERE \"Id\" = 'EQ-001';"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-U06 Atomic multi-item success")]
    public async Task U06_Multi_item_checkout_creates_both_records_and_updates_both_items()
    {
        await fixture.ResetSeededAsync();
        using var response = await Api.PostAsJsonAsync("/api/v1/checkout-requests", new
        {
            studentId = "ST-400", equipmentIds = new[] { "EQ-002", "EQ-006" }, expectedReturnDate = D.AddDays(2)
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var records = json.RootElement.GetProperty("borrowings").EnumerateArray().ToArray();
        Assert.Equal(2, records.Length);
        Assert.All(records, x => Assert.Equal("Active", x.GetProperty("status").GetString()));
        Assert.Equal(new[] { "EQ-002", "EQ-006" }, records.Select(x => x.GetProperty("equipmentId").GetString()).OrderBy(x => x).ToArray());
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\" WHERE \"StudentId\" = 'ST-400' AND \"Status\" = 'Active';"));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Equipment\" WHERE \"Id\" IN ('EQ-002', 'EQ-006') AND \"IsAvailable\" = TRUE;"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-U07 Student history")]
    public async Task U07_Student_history_is_scoped_and_distinguishes_empty_from_missing()
    {
        await fixture.ResetSeededAsync();
        using var existing = await Api.GetAsync("/api/v1/students/ST-100/borrowings");
        Assert.Equal(HttpStatusCode.OK, existing.StatusCode);
        using var existingJson = await JsonDocument.ParseAsync(await existing.Content.ReadAsStreamAsync());
        Assert.Equal(new[] { "BR-100-A", "BR-100-R" }, existingJson.RootElement.EnumerateArray().Select(x => x.GetProperty("id").GetString()).OrderBy(x => x).ToArray());
        Assert.All(existingJson.RootElement.EnumerateArray(), x => Assert.Equal("ST-100", x.GetProperty("studentId").GetString()));

        using var empty = await Api.GetAsync("/api/v1/students/ST-400/borrowings");
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        using var emptyJson = await JsonDocument.ParseAsync(await empty.Content.ReadAsStreamAsync());
        Assert.Empty(emptyJson.RootElement.EnumerateArray());
        using var missing = await Api.GetAsync("/api/v1/students/ST-MISSING/borrowings");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Lab6PostgresFact(DisplayName = "TC6-U08 Equipment history")]
    public async Task U08_Equipment_history_is_scoped_and_distinguishes_empty_from_missing()
    {
        await fixture.ResetSeededAsync();
        using var active = await Api.GetAsync("/api/v1/equipment/EQ-001/borrowings");
        Assert.Equal(HttpStatusCode.OK, active.StatusCode);
        using var activeJson = await JsonDocument.ParseAsync(await active.Content.ReadAsStreamAsync());
        Assert.Single(activeJson.RootElement.EnumerateArray());
        Assert.Equal("ST-100", activeJson.RootElement[0].GetProperty("studentId").GetString());
        Assert.Equal("Active", activeJson.RootElement[0].GetProperty("status").GetString());

        using var returned = await Api.GetAsync("/api/v1/equipment/EQ-003/borrowings");
        using var returnedJson = await JsonDocument.ParseAsync(await returned.Content.ReadAsStreamAsync());
        Assert.Equal("Returned", returnedJson.RootElement[0].GetProperty("status").GetString());
        using var empty = await Api.GetAsync("/api/v1/equipment/EQ-002/borrowings");
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        using var emptyJson = await JsonDocument.ParseAsync(await empty.Content.ReadAsStreamAsync());
        Assert.Empty(emptyJson.RootElement.EnumerateArray());
        using var missing = await Api.GetAsync("/api/v1/equipment/EQ-MISSING/borrowings");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Lab6PostgresFact(DisplayName = "TC6-U09 Search and ordering")]
    public async Task U09_Search_filters_combined_criteria_and_stable_ordering_work()
    {
        await fixture.ResetSeededAsync();
        using (var search = await Api.GetAsync("/api/v1/borrowings?search=ada&status=All&sort=borrowedDate&direction=asc"))
        {
            Assert.Equal(HttpStatusCode.OK, search.StatusCode);
            using var json = await JsonDocument.ParseAsync(await search.Content.ReadAsStreamAsync());
            Assert.Equal(2, json.RootElement.GetArrayLength());
            Assert.All(json.RootElement.EnumerateArray(), x => Assert.Equal("Ada Cruz", x.GetProperty("studentName").GetString()));
        }
        using (var active = await Api.GetAsync("/api/v1/borrowings?status=Active&search=camera&sort=borrowedDate&direction=asc"))
        {
            using var json = await JsonDocument.ParseAsync(await active.Content.ReadAsStreamAsync());
            Assert.Single(json.RootElement.EnumerateArray());
            Assert.Equal("BR-100-A", json.RootElement[0].GetProperty("id").GetString());
        }
        using (var noMatch = await Api.GetAsync("/api/v1/borrowings?search=not-a-real-item&status=All"))
        {
            Assert.Equal(HttpStatusCode.OK, noMatch.StatusCode);
            using var json = await JsonDocument.ParseAsync(await noMatch.Content.ReadAsStreamAsync());
            Assert.Empty(json.RootElement.EnumerateArray());
        }
        using (var ties = await Api.GetAsync("/api/v1/borrowings?sort=expectedReturnDate&direction=asc&status=All"))
        {
            using var json = await JsonDocument.ParseAsync(await ties.Content.ReadAsStreamAsync());
            Assert.Equal(new[] { "BR-100-A", "BR-100-R", "BR-300-A", "BR-300-B" },
                json.RootElement.EnumerateArray().Select(x => x.GetProperty("id").GetString()).ToArray());
        }
        using var invalid = await Api.GetAsync("/api/v1/borrowings?status=Unknown");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(4L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\";"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-U12 Register student")]
    public async Task U12_Register_student_returns_generated_identity_default_and_durable_row()
    {
        await fixture.ResetSeededAsync();
        using var response = await Api.PostAsJsonAsync("/api/v1/students", new { studentNumber = "ST-500", fullName = "Eli Park", contact = (string?)null });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var id = json.RootElement.GetProperty("id").GetString()!;
        Assert.StartsWith("/api/v1/students/", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Equal("ST-500", json.RootElement.GetProperty("studentNumber").GetString());
        Assert.True(json.RootElement.GetProperty("isEligible").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("contact").ValueKind);
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Students\" WHERE \"Id\" = '" + id.Replace("'", "''") + "' AND \"StudentNumberNormalized\" = 'ST-500';"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-U13 Update student")]
    public async Task U13_Update_student_preserves_id_and_borrowing_links_and_searches()
    {
        await fixture.ResetSeededAsync();
        using (var found = await Api.GetAsync("/api/v1/students?search=ST-100"))
        {
            using var json = await JsonDocument.ParseAsync(await found.Content.ReadAsStreamAsync());
            Assert.Contains(json.RootElement.EnumerateArray(), x => x.GetProperty("id").GetString() == "ST-100");
        }
        using (var noMatch = await Api.GetAsync("/api/v1/students?search=absent-value"))
        {
            using var json = await JsonDocument.ParseAsync(await noMatch.Content.ReadAsStreamAsync());
            Assert.Empty(json.RootElement.EnumerateArray());
        }
        using var update = await Api.PutAsJsonAsync("/api/v1/students/ST-100", new { studentNumber = "ST-100", fullName = "Ada Cruz Updated", contact = "ada@example.test" });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using var updated = await JsonDocument.ParseAsync(await update.Content.ReadAsStreamAsync());
        Assert.Equal("ST-100", updated.RootElement.GetProperty("id").GetString());
        Assert.Equal("Ada Cruz Updated", updated.RootElement.GetProperty("fullName").GetString());
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\" WHERE \"StudentId\" = 'ST-100';"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-U14 Eligibility transitions")]
    public async Task U14_Restriction_blocks_checkout_but_allows_return_then_reenable()
    {
        await fixture.ResetSeededAsync();
        using var restrict = await Api.PatchAsJsonAsync("/api/v1/students/ST-100/eligibility", new { isEligible = false });
        Assert.Equal(HttpStatusCode.OK, restrict.StatusCode);
        using var blocked = await Api.PostAsJsonAsync("/api/v1/borrowings", new { studentId = "ST-100", equipmentId = "EQ-002", expectedReturnDate = D.AddDays(2) });
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        using var returned = await Api.PostAsJsonAsync("/api/v1/borrowings/BR-100-A/return", new { });
        Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
        using var permit = await Api.PatchAsJsonAsync("/api/v1/students/ST-100/eligibility", new { isEligible = true });
        Assert.Equal(HttpStatusCode.OK, permit.StatusCode);
        using var checkout = await Api.PostAsJsonAsync("/api/v1/borrowings", new { studentId = "ST-100", equipmentId = "EQ-002", expectedReturnDate = D.AddDays(2) });
        Assert.Equal(HttpStatusCode.Created, checkout.StatusCode);
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\" WHERE \"StudentId\" = 'ST-100' AND \"EquipmentId\" = 'EQ-002' AND \"Status\" = 'Active';"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-U15 Register equipment")]
    public async Task U15_Register_equipment_defaults_available_and_returns_location()
    {
        await fixture.ResetSeededAsync();
        using var response = await Api.PostAsJsonAsync("/api/v1/equipment", new { equipmentCode = "EQ-008", name = "Webcam", description = "USB camera" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        Assert.Equal("EQ-008", json.RootElement.GetProperty("equipmentCode").GetString());
        Assert.True(json.RootElement.GetProperty("isAvailable").GetBoolean());
        Assert.StartsWith("/api/v1/equipment/", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Equipment\" WHERE \"IdentifierNormalized\" = 'EQ-008' AND \"IsAvailable\" = TRUE;"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-U16 Update equipment")]
    public async Task U16_Descriptive_update_preserves_borrowed_item_state_and_history()
    {
        await fixture.ResetSeededAsync();
        using var response = await Api.PutAsJsonAsync("/api/v1/equipment/EQ-001", new { equipmentCode = "EQ-001", name = "Mirrorless Camera", description = "Updated description" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        Assert.Equal("EQ-001", json.RootElement.GetProperty("id").GetString());
        Assert.Equal("Mirrorless Camera", json.RootElement.GetProperty("name").GetString());
        Assert.False(json.RootElement.GetProperty("isAvailable").GetBoolean());
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\" WHERE \"EquipmentId\" = 'EQ-001';"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-E01 Normalized uniqueness")]
    public async Task E01_Normalized_student_and_equipment_identifiers_are_rejected_by_postgres()
    {
        await fixture.ResetSeededAsync();
        using var student = await Api.PostAsJsonAsync("/api/v1/students", new { studentNumber = "ST-500", fullName = "Eli Park", contact = (string?)null });
        Assert.Equal(HttpStatusCode.Created, student.StatusCode);
        using var studentDuplicate = await Api.PostAsJsonAsync("/api/v1/students", new { studentNumber = " st-500 ", fullName = "Duplicate Student", contact = (string?)null });
        Assert.Equal(HttpStatusCode.Conflict, studentDuplicate.StatusCode);
        using var equipment = await Api.PostAsJsonAsync("/api/v1/equipment", new { equipmentCode = "eq-008", name = "Webcam", description = (string?)null });
        Assert.Equal(HttpStatusCode.Created, equipment.StatusCode);
        using var equipmentDuplicate = await Api.PostAsJsonAsync("/api/v1/equipment", new { equipmentCode = " EQ-008 ", name = "Duplicate Item", description = (string?)null });
        Assert.Equal(HttpStatusCode.Conflict, equipmentDuplicate.StatusCode);
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Students\" WHERE \"StudentNumberNormalized\" = 'ST-500';"));
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Equipment\" WHERE \"IdentifierNormalized\" = 'EQ-008';"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-E02 Limit boundaries")]
    public async Task E02_Single_multi_and_over_limit_boundaries_have_exact_state()
    {
        await fixture.ResetSeededAsync();
        using (var single = await Api.PostAsJsonAsync("/api/v1/borrowings", new { studentId = "ST-300", equipmentId = "EQ-002", expectedReturnDate = D.AddDays(2) }))
            Assert.Equal(HttpStatusCode.Created, single.StatusCode);
        Assert.Equal(3L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\" WHERE \"StudentId\" = 'ST-300' AND \"Status\" = 'Active';"));
        Assert.False(await fixture.ScalarAsync<bool>("SELECT \"IsAvailable\" FROM \"Equipment\" WHERE \"Id\" = 'EQ-002';"));

        await fixture.ResetSeededAsync();
        using (var multi = await Api.PostAsJsonAsync("/api/v1/checkout-requests", new { studentId = "ST-100", equipmentIds = new[] { "EQ-002", "EQ-006" }, expectedReturnDate = D.AddDays(2) }))
            Assert.Equal(HttpStatusCode.Created, multi.StatusCode);
        Assert.Equal(3L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\" WHERE \"StudentId\" = 'ST-100' AND \"Status\" = 'Active';"));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Equipment\" WHERE \"Id\" IN ('EQ-002','EQ-006') AND \"IsAvailable\";"));

        await fixture.ResetSeededAsync();
        using var overLimit = await Api.PostAsJsonAsync("/api/v1/checkout-requests", new { studentId = "ST-300", equipmentIds = new[] { "EQ-002", "EQ-006" }, expectedReturnDate = D.AddDays(2) });
        Assert.Equal(HttpStatusCode.Conflict, overLimit.StatusCode);
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\" WHERE \"StudentId\" = 'ST-300' AND \"Status\" = 'Active';"));
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Equipment\" WHERE \"Id\" IN ('EQ-002','EQ-006') AND \"IsAvailable\";"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-E03 Protocol errors")]
    public async Task E03_Protocol_errors_have_expected_status_safe_body_and_no_writes()
    {
        await fixture.ResetSeededAsync();
        var baseline = await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\";");
        using var invalidJson = await Api.PostAsync("/api/v1/students", new StringContent("{", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, invalidJson.StatusCode);
        using var invalidFields = await Api.PostAsJsonAsync("/api/v1/students", new { studentNumber = " ", fullName = " " });
        Assert.Equal(HttpStatusCode.BadRequest, invalidFields.StatusCode);
        using var invalidDate = await Api.PostAsJsonAsync("/api/v1/borrowings", new { studentId = "ST-400", equipmentId = "EQ-002", expectedReturnDate = D });
        Assert.Equal(HttpStatusCode.BadRequest, invalidDate.StatusCode);
        using var missing = await Api.GetAsync("/api/v1/students/ST-MISSING");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var unknown = await Api.GetAsync("/api/v1/no-such-route");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        using var wrongMethod = await Api.DeleteAsync("/api/v1/equipment");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, wrongMethod.StatusCode);
        using var conflict = await Api.PostAsJsonAsync("/api/v1/borrowings", new { studentId = "ST-400", equipmentId = "EQ-001", expectedReturnDate = D.AddDays(2) });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        using var error = await JsonDocument.ParseAsync(await invalidFields.Content.ReadAsStreamAsync());
        Assert.False(error.RootElement.TryGetProperty("stackTrace", out _));
        Assert.Equal(baseline, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\";"));
        Assert.True(await fixture.ScalarAsync<bool>("SELECT \"IsAvailable\" FROM \"Equipment\" WHERE \"Id\" = 'EQ-002';"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-E04 PostgreSQL rollback")]
    public async Task E04_Post_insert_postgres_fault_rolls_back_every_checkout_write()
    {
        await fixture.ResetSeededAsync();
        await fixture.ExecuteSqlAsync("""
            CREATE FUNCTION lab6_fail_after_insert() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW."EquipmentId" = 'EQ-006' THEN RAISE EXCEPTION 'Injected Lab 6 checkout fault'; END IF;
                RETURN NEW;
            END; $$;
            CREATE TRIGGER lab6_fail_after_insert AFTER INSERT ON "Borrowings"
            FOR EACH ROW EXECUTE FUNCTION lab6_fail_after_insert();
            """);
        using var response = await Api.PostAsJsonAsync("/api/v1/checkout-requests", new { studentId = "ST-400", equipmentIds = new[] { "EQ-002", "EQ-006" }, expectedReturnDate = D.AddDays(2) });
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("server_error", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Injected Lab 6", body, StringComparison.Ordinal);
        Assert.Equal(4L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\";"));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\" WHERE \"EquipmentId\" IN ('EQ-002','EQ-006');"));
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Equipment\" WHERE \"Id\" IN ('EQ-002','EQ-006') AND \"IsAvailable\";"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-E05 Stale and conflicting state")]
    public async Task E05_Stale_checkout_conflicts_and_database_rejects_second_active_row()
    {
        await fixture.ResetSeededAsync();
        using var observed = await Api.GetAsync("/api/v1/equipment/EQ-002");
        using var observedJson = await JsonDocument.ParseAsync(await observed.Content.ReadAsStreamAsync());
        Assert.True(observedJson.RootElement.GetProperty("isAvailable").GetBoolean());
        using var first = await Api.PostAsJsonAsync("/api/v1/borrowings", new { studentId = "ST-400", equipmentId = "EQ-002", expectedReturnDate = D.AddDays(2) });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        using var stale = await Api.PostAsJsonAsync("/api/v1/checkout-requests", new { studentId = "ST-100", equipmentIds = new[] { "EQ-002", "EQ-006" }, expectedReturnDate = D.AddDays(2) });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\" WHERE \"EquipmentId\" = 'EQ-002' AND \"Status\" = 'Active';"));
        Assert.True(await fixture.ScalarAsync<bool>("SELECT \"IsAvailable\" FROM \"Equipment\" WHERE \"Id\" = 'EQ-006';"));

        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("INSERT INTO \"Borrowings\" (\"Id\", \"StudentId\", \"EquipmentId\", \"CheckoutDate\", \"ExpectedReturnDate\", \"Status\") VALUES ('BR-DIRECT-CONFLICT', 'ST-100', 'EQ-002', @checkout, @expected, 'Active');", connection);
        command.Parameters.AddWithValue("checkout", D);
        command.Parameters.AddWithValue("expected", D.AddDays(2));
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\" WHERE \"EquipmentId\" = 'EQ-002' AND \"Status\" = 'Active';"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-E06 Optional and protected fields")]
    public async Task E06_Optional_fields_persist_as_null_and_protected_fields_are_rejected()
    {
        await fixture.ResetSeededAsync();
        using var student = await Api.PostAsJsonAsync("/api/v1/students", new { studentNumber = "ST-500", fullName = "Eli Park", contact = (string?)null });
        Assert.Equal(HttpStatusCode.Created, student.StatusCode);
        using var equipment = await Api.PostAsJsonAsync("/api/v1/equipment", new { equipmentCode = "EQ-008", name = "Webcam", description = (string?)null });
        Assert.Equal(HttpStatusCode.Created, equipment.StatusCode);
        using var studentJson = await JsonDocument.ParseAsync(await student.Content.ReadAsStreamAsync());
        using var equipmentJson = await JsonDocument.ParseAsync(await equipment.Content.ReadAsStreamAsync());
        Assert.Equal(JsonValueKind.Null, studentJson.RootElement.GetProperty("contact").ValueKind);
        Assert.Equal(JsonValueKind.Null, equipmentJson.RootElement.GetProperty("description").ValueKind);

        using var protectedEquipment = await Api.PutAsJsonAsync("/api/v1/equipment/EQ-002", new { equipmentCode = "EQ-002", name = "Laptop", description = (string?)null, isAvailable = false });
        Assert.Equal(HttpStatusCode.BadRequest, protectedEquipment.StatusCode);
        using var protectedBorrowing = await Api.PostAsJsonAsync("/api/v1/borrowings", new { studentId = "ST-400", equipmentId = "EQ-002", expectedReturnDate = D.AddDays(2), status = "Returned" });
        Assert.Equal(HttpStatusCode.BadRequest, protectedBorrowing.StatusCode);
        Assert.True(await fixture.ScalarAsync<bool>("SELECT \"IsAvailable\" FROM \"Equipment\" WHERE \"Id\" = 'EQ-002';"));
        Assert.Equal(4L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\";"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-E07 Transport and uncertain outcome")]
    public async Task E07_Client_distinguishes_no_response_server_error_and_unknown_outcome_without_retry()
    {
        await fixture.ResetSeededAsync();
        var noResponseHandler = new StubHandler(_ => throw new HttpRequestException("simulated unreachable host"));
        using (var client = new HttpClient(noResponseHandler) { BaseAddress = new Uri("http://localhost/") })
        {
            var result = await new HttpStudentRepository(client).RegisterAsync("ST-501", "Fay Tan", null);
            Assert.Equal(OpOutcome.UnknownOutcome, result.Outcome);
            Assert.Equal(1, noResponseHandler.RequestCount);
            Assert.Contains("unknown", result.Message, StringComparison.OrdinalIgnoreCase);
        }

        var serverErrorHandler = new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = JsonContent.Create(new { code = "server_error", message = "The request could not be completed." })
        }));
        using (var client = new HttpClient(serverErrorHandler) { BaseAddress = new Uri("http://localhost/") })
        {
            var result = await new HttpStudentRepository(client).RegisterAsync("ST-501", "Fay Tan", null);
            Assert.Equal(OpOutcome.Failed, result.Outcome);
            Assert.Equal(1, serverErrorHandler.RequestCount);
            Assert.DoesNotContain("simulated", result.Message, StringComparison.OrdinalIgnoreCase);
        }

        var unknownHandler = new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = JsonContent.Create(new { code = "unknown_outcome", message = "The commit result is uncertain. Refresh records before retrying." })
        }));
        using (var client = new HttpClient(unknownHandler) { BaseAddress = new Uri("http://localhost/") })
        {
            var result = await new HttpStudentRepository(client).RegisterAsync("ST-501", "Fay Tan", null);
            Assert.Equal(OpOutcome.UnknownOutcome, result.Outcome);
            Assert.Equal(1, unknownHandler.RequestCount);
        }
        Assert.Equal(4L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Students\";"));
    }

    [Lab6PostgresFact(DisplayName = "TC6-E08 Fresh connections and restart")]
    public async Task E08_New_context_and_actual_api_process_restart_preserve_state()
    {
        await fixture.ResetSeededAsync();
        using var student = await Api.PostAsJsonAsync("/api/v1/students", new { studentNumber = "ST-501", fullName = "Fay Tan", contact = (string?)null });
        Assert.Equal(HttpStatusCode.Created, student.StatusCode);
        using var studentJson = await JsonDocument.ParseAsync(await student.Content.ReadAsStreamAsync());
        var studentId = studentJson.RootElement.GetProperty("id").GetString()!;
        using var item = await Api.PostAsJsonAsync("/api/v1/equipment", new { equipmentCode = "EQ-009", name = "Scanner", description = (string?)null });
        Assert.Equal(HttpStatusCode.Created, item.StatusCode);

        using var checkout = await Api.PostAsJsonAsync("/api/v1/borrowings", new { studentId, equipmentId = "EQ-009", expectedReturnDate = D.AddDays(2) });
        Assert.Equal(HttpStatusCode.Created, checkout.StatusCode);
        using var checkoutJson = await JsonDocument.ParseAsync(await checkout.Content.ReadAsStreamAsync());
        var borrowingId = checkoutJson.RootElement.GetProperty("id").GetString()!;
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\" WHERE \"Id\" = '" + borrowingId.Replace("'", "''") + "' AND \"StudentId\" = '" + studentId.Replace("'", "''") + "' AND \"EquipmentId\" = 'EQ-009' AND \"Status\" = 'Active';"));
        Assert.False(await fixture.ScalarAsync<bool>("SELECT \"IsAvailable\" FROM \"Equipment\" WHERE \"Id\" = 'EQ-009';"));

        using var returned = await Api.PostAsJsonAsync($"/api/v1/borrowings/{Uri.EscapeDataString(borrowingId)}/return", new { });
        Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM \"Borrowings\" WHERE \"Id\" = '" + borrowingId.Replace("'", "''") + "' AND \"Status\" = 'Returned' AND \"ActualReturnDate\" = DATE '" + D.ToString("yyyy-MM-dd") + "';"));
        Assert.True(await fixture.ScalarAsync<bool>("SELECT \"IsAvailable\" FROM \"Equipment\" WHERE \"Id\" = 'EQ-009';"));

        var port = ReservePort();
        using var first = StartApiProcess(port, fixture.ConnectionString);
        try
        {
            using var processClient = await WaitForApiAsync(port, first);
            using var beforeRestart = await processClient.GetAsync($"/api/v1/borrowings/{Uri.EscapeDataString(borrowingId)}");
            Assert.Equal(HttpStatusCode.OK, beforeRestart.StatusCode);
        }
        finally
        {
            await StopProcessAsync(first);
        }

        using var second = StartApiProcess(port, fixture.ConnectionString);
        try
        {
            using var restartedClient = await WaitForApiAsync(port, second);
            using var afterRestart = await restartedClient.GetAsync($"/api/v1/borrowings/{Uri.EscapeDataString(borrowingId)}");
            Assert.Equal(HttpStatusCode.OK, afterRestart.StatusCode);
            using var restartedJson = await JsonDocument.ParseAsync(await afterRestart.Content.ReadAsStreamAsync());
            Assert.Equal("Returned", restartedJson.RootElement.GetProperty("status").GetString());
            Assert.Equal(studentId, restartedJson.RootElement.GetProperty("studentId").GetString());
            Assert.Equal("EQ-009", restartedJson.RootElement.GetProperty("equipmentId").GetString());
            Assert.True(await fixture.ScalarAsync<bool>("SELECT \"IsAvailable\" FROM \"Equipment\" WHERE \"Id\" = 'EQ-009';"));
        }
        finally
        {
            await StopProcessAsync(second);
        }
    }

    private static int ReservePort()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static Process StartApiProcess(int port, string connectionString)
    {
        var apiAssembly = typeof(Program).Assembly.Location;
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        if (!File.Exists(dotnet))
            dotnet = "dotnet";
        var start = new ProcessStartInfo(dotnet)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(apiAssembly);
        start.Environment["ConnectionStrings__CampusDb"] = connectionString;
        start.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{port}";
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Testing";
        return Process.Start(start) ?? throw new InvalidOperationException("Could not start the Lab 6 API restart harness.");
    }

    private static async Task<HttpClient> WaitForApiAsync(int port, Process process)
    {
        var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
        for (var attempt = 0; attempt < 60; attempt++)
        {
            if (process.HasExited)
            {
                client.Dispose();
                throw new InvalidOperationException("The Lab 6 API process exited before becoming ready.");
            }
            try
            {
                using var response = await client.GetAsync("openapi/v1.json");
                if (response.IsSuccessStatusCode)
                    return client;
            }
            catch (HttpRequestException) { }
            await Task.Delay(250);
        }
        client.Dispose();
        throw new TimeoutException("The Lab 6 API restart harness did not become ready.");
    }

    private static async Task StopProcessAsync(Process process)
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return send(request);
        }
    }
}
