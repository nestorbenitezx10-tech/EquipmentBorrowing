# Laboratory Activity 6 — Verification Report

## Scope

Lab 6 verifies the Activity 5 ASP.NET Core API through its real HTTP pipeline and PostgreSQL persistence, and checks the desktop HTTP repository's handling of transport and server outcomes. Automated database tests use a fixed date, deterministic S1–S4 and E1–E7 fixtures, independent connections for state assertions, and an isolated database. Each scenario resets only the dedicated Lab 6 database.

The suite has 22 automated objectives and two manual desktop checks. `D` is fixed at 2026-11-10 so checkout and return-date assertions are repeatable. PostgreSQL tests require the exact database name `campus_equipment_lab6_test` on a loopback host; the fixture rejects other database names or hosts before modifying data.

## Automated objective traceability

| Objective | Automated case | Coverage | Current result |
| --- | --- | --- | --- |
| TC6-U01 | `U01_Catalog_returns_seeded_items_and_empty_results` | Catalog contents, related state, and empty results | Passed in the user's local PostgreSQL run; 1 passed, 0 failed, 0 skipped |
| TC6-U02 | `U02_Available_filter_includes_only_available_items_and_handles_empty_catalog` | Available filter, empty filtered catalog, no writes | Passed in the user's local PostgreSQL run; 1 passed, 0 failed, 0 skipped |
| TC6-U03 | `U03_Single_checkout_returns_location_and_persists_matching_state` | HTTP 201 and Location, IDs, dates, status, persistence | Passed in the user's local PostgreSQL run; 1 passed, 0 failed, 0 skipped |
| TC6-U04 | `U04_Active_list_contains_related_active_records_and_excludes_returned` | Active list excludes returned records and includes related names | Passed in the user's local PostgreSQL run; 1 passed, 0 failed, 0 skipped |
| TC6-U05 | `U05_Return_retains_identity_sets_date_and_rejects_repeat` | Return identity/date/state and repeat-return conflict | Passed in the user's local PostgreSQL run; 1 passed, 0 failed, 0 skipped |
| TC6-U06 | `U06_Multi_item_checkout_creates_both_records_and_updates_both_items` | Atomic successful multi-item checkout and persisted availability | First run returned 409 because multi-item checkout used the system date instead of the test clock. Clock handling fixed; PostgreSQL rerun pending. |
| TC6-U07 | `U07_Student_history_is_scoped_and_distinguishes_empty_from_missing` | Student history, empty history, and missing student | Implemented; not run against PostgreSQL |
| TC6-U08 | `U08_Equipment_history_is_scoped_and_distinguishes_empty_from_missing` | Equipment history, empty history, and missing equipment | Implemented; not run against PostgreSQL |
| TC6-U09 | `U09_Search_filters_combined_criteria_and_stable_ordering_work` | Combined search/status filter and sort order | Implemented; not run against PostgreSQL |
| TC6-U12 | `U12_Register_student_returns_generated_identity_default_and_durable_row` | Student registration, response, and persistence | Implemented; not run against PostgreSQL |
| TC6-U13 | `U13_Update_student_preserves_id_and_borrowing_links_and_searches` | Student update and search | Implemented; not run against PostgreSQL |
| TC6-U14 | `U14_Restriction_blocks_checkout_but_allows_return_then_reenable` | Eligibility changes and checkout enforcement | Implemented; not run against PostgreSQL |
| TC6-U15 | `U15_Register_equipment_defaults_available_and_returns_location` | Equipment registration and availability | Implemented; not run against PostgreSQL |
| TC6-U16 | `U16_Descriptive_update_preserves_borrowed_item_state_and_history` | Equipment update and persisted values | Implemented; not run against PostgreSQL |
| TC6-E01 | `E01_Normalized_student_and_equipment_identifiers_are_rejected_by_postgres` | Normalized student/equipment uniqueness | Implemented; not run against PostgreSQL |
| TC6-E02 | `E02_Single_multi_and_over_limit_boundaries_have_exact_state` | Input length and validation boundaries | Implemented; not run against PostgreSQL |
| TC6-E03 | `E03_Protocol_errors_have_expected_status_safe_body_and_no_writes` | Malformed body, invalid input/date, missing, unknown route, wrong method, conflict, no writes | Implemented; not run against PostgreSQL |
| TC6-E04 | `E04_Post_insert_postgres_fault_rolls_back_every_checkout_write` | PostgreSQL trigger failure and transaction rollback | Implemented; not run against PostgreSQL |
| TC6-E05 | `E05_Stale_checkout_conflicts_and_database_rejects_second_active_row` | Stale availability and database unique-active conflict | Implemented; not run against PostgreSQL |
| TC6-E06 | `E06_Optional_fields_persist_as_null_and_protected_fields_are_rejected` | Nullable fields and rejected client-supplied protected state | Implemented; not run against PostgreSQL |
| TC6-E07 | `E07_Client_distinguishes_no_response_server_error_and_unknown_outcome_without_retry` | Desktop client handling for network failure, server error, unknown outcome, and no retry | Implemented; not run against PostgreSQL |
| TC6-E08 | `E08_New_context_and_actual_api_process_restart_preserve_state` | Fresh DB reads and API process restart persistence | Implemented; not run against PostgreSQL |

## Manual desktop checks

These require launching the Avalonia desktop and API on the user's Windows machine. They are intentionally not reported as passed based only on source inspection.

| Objective | Procedure | Result / evidence |
| --- | --- | --- |
| MA6-01 — Responsive UI | Start the PostgreSQL API and Avalonia desktop. While loading equipment, students, and borrowing history, resize the window and exercise an empty search result. Confirm the application stays responsive, presents results/errors, and does not freeze. Capture a screenshot or short recording with the status message visible. | Not run; attach local observation evidence here. |
| MA6-02 — Independent API and synchronization | Start the API and desktop as separate processes. Register/update a student and equipment item in the desktop, borrow and return an item, then inspect the API/DB state. Stop and restart the API, refresh the desktop, and verify the persisted status and history agree. Capture desktop and API/DB evidence. | Not run; attach local observation evidence here. |

## Running the automated cases on Windows

1. Install and start PostgreSQL locally.
2. Create a new, empty database named `campus_equipment_lab6_test`. Do not point this variable to `campus_equipment_lab5` or any other database: each test truncates the dedicated test tables.
3. In PowerShell, set a local connection string. Use your own PostgreSQL username/password and keep it out of source control and screenshots:

   ```powershell
   $env:LAB6_TEST_CONNECTION_STRING = 'Host=localhost;Port=5432;Database=campus_equipment_lab6_test;Username=postgres;Password=<your-local-password>'
   ```

4. From the repository root, run:

   ```powershell
   dotnet restore
   .\scripts\run-lab6-tests.ps1
   ```

The API applies its schema during test-host startup. The runner and fixture both enforce the dedicated database name and local host. No database password belongs in the repository.

## Evidence in this workspace

- `dotnet restore EquipmentBorrowing/tests/EquipmentBorrowing.Tests/EquipmentBorrowing.Tests.csproj` — passed.
- `dotnet build EquipmentBorrowing/tests/EquipmentBorrowing.Tests/EquipmentBorrowing.Tests.csproj --no-restore --verbosity minimal -m:1` — passed, 0 warnings and 0 errors.
- `dotnet test EquipmentBorrowing/tests/EquipmentBorrowing.Tests/EquipmentBorrowing.Tests.csproj --no-build --no-restore --verbosity normal -m:1` — passed 3 existing tests; the 22 Lab 6 PostgreSQL cases were skipped because `LAB6_TEST_CONNECTION_STRING` was not configured. This is not a PostgreSQL integration pass.
- The user later ran only `U01_Catalog_returns_seeded_items_and_empty_results` with the Lab 6 PostgreSQL connection configured; the supplied test summary reports 1 passed, 0 failed, 0 skipped. The actual terminal screenshot has not yet been added to the repository.
- Screenshot evidence for the passing U01 run: [TC6-U01](screenshots/lab6/TC6-U01.png).
- The user later ran only `U02_Available_filter_includes_only_available_items_and_handles_empty_catalog` with the Lab 6 PostgreSQL connection configured; the supplied test summary reports 1 passed, 0 failed, 0 skipped. Screenshot evidence: [TC6-U02](screenshots/lab6/TC6-U02.png).
- The user's first U03 run returned HTTP 201 and completed checkout, then exposed an assertion issue with the test server's relative `Location` value. After the assertion fix, U03 passed; screenshot evidence: [TC6-U03](screenshots/lab6/TC6-U03.png).
- The user ran `U04_Active_list_contains_related_active_records_and_excludes_returned`; the supplied test summary reports 1 passed, 0 failed, 0 skipped. Screenshot evidence: [TC6-U04](screenshots/lab6/TC6-U04.png).
- The user ran `U05_Return_retains_identity_sets_date_and_rejects_repeat`; the supplied test summary reports 1 passed, 0 failed, 0 skipped. Screenshot evidence: [TC6-U05](screenshots/lab6/TC6-U05.png).
- The user's first U06 run returned 409 because `RequestMultiBorrowingAsync` compared the fixed test return date with the system date. Multi-item checkout now uses the injected clock used by the API tests; PostgreSQL rerun is pending.
- PostgreSQL was unavailable in this workspace at execution time. The U06 rerun, 16 other database cases, and both manual desktop checks remain pending.

