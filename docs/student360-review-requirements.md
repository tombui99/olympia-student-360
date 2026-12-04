# Student 360 requirements: BCM-01–04, IT-04–06 and YT-01

## Subject gradebooks (BCM-01, BCM-02, BCM-04)

Open **Sổ điểm bộ môn / Subject gradebooks** from the sidebar or the Reports page.
Select a Canvas subject, an individual Canvas course, or a configured Master Class.
The gradebook/Master Class selector reuses the searchable report dropdown in single-selection
mode. Search matches class names and term details without requiring Vietnamese accents;
clearing the selection returns to the subject filter.
Filters include academic year, semester, grade, homeroom, assignment group/coefficient,
individual assignment, submission status, calendar month and Monday–Sunday week.
The assignment selector supports searching within the selected gradebook.

Each detail row is a stored Canvas submission, with its student, original course and assignment,
assignment group, raw score/possible points, due date, submission time and status. Zero scores
remain zero; ungraded scores stay blank. HS1/HS2/HS3 labels use the existing literal Canvas
assignment-group rules. Excused work is separate from submitted, missing and late counts.
Submitted counts include late submissions, so the cards are not mutually exclusive categories.
The due date, including a student's Canvas due-date override, owns the week/month/semester.
Undated work is available only without those date selections.

Queries apply authorization and all filters before counts and pagination. Excel collects the
filtered pages, up to the existing 25,000-row limit, and uses the filters of the displayed result
even when the user has edited controls without rerunning the report. Existing aggregate-based
school reports retain their own documented event-date semantics.

## Master Class (BCM-03)

Administrators and school administration can create and edit an explicit mapping in
**Configure Master Classes** on the gradebook page. A mapping has a name, grade and selected
Canvas course IDs. A gradebook can combine the child courses or select one child course.
No Canvas course name, ID, code or source score is rewritten. Courses with a conflicting
structured grade are rejected. The school must confirm the actual subject and child-course
mapping; no production mappings are inferred from names or seeded by this change.

## Department permissions and UCC (IT-04)

Use **Administration → User Access Management** to assign the `DepartmentHead` or
`DepartmentDeputy` scope and subjects from the SIS catalogue. The catalogue combines subject
references from SIS courses (all school levels) and primary gradebooks, keyed by the SIS subject ID.
Canvas course access uses the controlled subject resolver and configured course mappings, never
all courses in a Canvas subaccount. Unmatched SIS subjects grant SIS marks only. The school must
confirm mappings for courses whose subjects the resolver does not recognise.
Heads have no automatic school-level restriction. Deputies additionally require assigned
school levels. Class/grade/academic grants cannot bypass the deputy's school-level boundary.
An empty subject assignment grants no academic course data.

Permissions are reloaded on every API request. EF filters scope Canvas courses, sections,
assignments, enrollments, submissions, course scores and both aggregate tables, plus SIS marks.
Existing `canvas:` department assignments must be selected again as SIS subjects and saved;
legacy subaccount assignments no longer grant Canvas access. The editor removes obsolete choices
from the displayed selection so they cannot block saving the new SIS assignments.
Permission identities participate in cache keys. Overall stored risk snapshots, whole-school
workspace metrics and authored full transcripts are unavailable to department-scoped viewers
because they include unrelated subjects. Subject reports and the permitted profile learning data
remain available. Reload the browser after changing assignments to refresh navigation.

`UCC` is a separate capability for career guidance, university applications and overseas study
records. It controls navigation, profile sections and server endpoints. Academic access alone
does not grant UCC. Health and bus access still require their respective scopes.

## SIS bus logs (IT-05)

**Bus management** defaults to SIS trip logs; a separate tab retains manual bus exceptions.
The same paginated log appears in each student's Transport section. Source deletion and
student-population access are applied before counts and pagination. Only records linked by
the stable SchoolOnline student identity are shown; student names never establish identity.

The SchoolOnline v1 manual describes one daily record containing `pick_up` and `drop_off`.
Both directions display the source route, free-text expected boarding/alighting time,
`boarded_at`, `alighted_at`, monitor name and `note`. Missing timestamps remain blank.
Actual timestamps display in Vietnam time. Ordinary trips do not create manual violations or
change the existing risk rules. Date range and student/class search apply before pagination.

Bus ingestion is enabled by default alongside `schools,students,health/visits,gradebooks` and requires
`bus.read`. Existing `SIS_RESOURCES` overrides must include `bus/attendances`. The existing SIS daily
window/cursor/watermark pipeline backfills a newly enabled feed from the school year's start.
The Reports page includes SIS trip counts and distinct students by route and direction, using persisted
bus measures with the shared period filters and access rules. Manual exceptions retain their separate
safety report and risk semantics. No credential or permission change is needed when `bus.read` is already granted.

## Primary profiles and health surveys (IT-06, YT-01)

The current SIS roster already covers grades 1–4. Their profiles retain homeroom, health,
parent and bus sections, and the Learning section reads the primary SIS gradebook. The profile
API now skips Canvas averages and the Canvas summary for grades 1–4 so old Canvas facts cannot
be presented as their current learning results. Grades 5–12 retain Canvas learning data.
Primary results group each subject's assessment items within the semester and stage. The canonical
semester/stage heading always appears; each row also retains its SIS assessment-round label,
item name, mark and comment. The page explains that these are separate assessment items, not
duplicate subject totals, and does not average them.

The Health & wellbeing section now supports adding and editing health surveys with survey date,
title/round, results and recommendations/follow-up. Results retain multiline text, author and
update time. Health and student-population access are enforced on every read/write. Surveys
are separate Student 360 records; SIS-owned health visits remain read-only.
The exact field layout of the school's survey document linked in tracker cell P64 remains
unverified. After the user authorized the existing Olympia school-account sign-in, SharePoint
reported that the account has no access to the containing site. Read access or a shared copy
of that document is required to verify the template. The current entry form captures general
survey results and follow-up rather than claiming a template-specific schema.

## Schema and deployment

The 4 December school-feedback update addresses the latest rejected rounds for **BGH-02,
VPT-01, VPT-10, IT-04 and IT-06**. Earlier rejected rounds that were later approved remain complete.

- Homework achievement adds a class/subject comparison with qualifying counts, enrolled totals,
  scored-student counts and percentages. Cell drill-down and Excel use the displayed coefficient,
  threshold, period, subject and class. Changing coefficient clears a stale exact-group selection.
  HS1 includes the individual HS1.1–HS1.4 groups; selecting an individual category narrows it.
- GPA formats retain numeric/letter results for all sports and arts. Only the bilingual 10-point
  format groups those subjects as pass/fail. Explicit historical Pass/Fail marks remain unchanged.
- Excluding subjects recalculates GPA before pagination, in the preview and in PDF. Academic GPA
  includes the current year's S1 GPA when annual GPA is unavailable. Full-year courses remain
  one credit while S2 is pending. Recorded course dates covering at most 200 days default to half
  a credit; missing duration stays at one credit, and saved school credit overrides take precedence.
  The school's confirmed IELTS/Entrepreneurship electives default to half a credit when a completed
  annual result and exactly one recorded semester identify the taught half-year; this does not apply
  to an incomplete current year or to other subjects with missing marks.
  A confirmed half-credit course can use its
  taught semester as its annual result.
- Historical grade parsing recognises QT/MP classes. Individual transcripts resolve a cohort per
  academic year from distinct course evidence; explicit saved grade corrections take precedence.
- The current bilingual PDF already spells `HIỆU TRƯỞNG/ PRINCIPAL` correctly. A PDF regression
  check and rendered review confirm it.

Migration `20261204080000_IndexSisCourseSubjects` backfills subject IDs from previously imported
SIS course documents. It is idempotent and changes only catalogue metadata. The SIS default resource
set now includes `courses`, requiring the existing `courses.read` vendor scope; explicit resource
overrides must include it to keep the full subject catalogue current. Deploy the API migration and
frontend together, run SIS sync, then reassign legacy department grants using SIS subjects.

Migration `20261130100054_AddStudent360ReviewFeatures` adds Master Classes/memberships,
teacher subject assignments, health surveys and the indexed SIS subject identity. It backfills
the identity from existing gradebook JSON without requiring a SIS reimport. Its operations
support the application's interrupted-MySQL-DDL recovery workflow.

After code review, deploy the API migration and frontend together, confirm school mappings
and access assignments, and enable/import the bus resource where an explicit resource override
exists. Verify the deployed API revision and frontend after the workflows complete.
