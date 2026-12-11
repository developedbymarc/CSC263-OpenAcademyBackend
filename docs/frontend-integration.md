# Frontend API integration

This document describes the current API contract for the frontend and generated TypeScript SDK.

## Generate the SDK

In Development, the API exposes OpenAPI and Scalar. Open Scalar at `/scalar/v1`, download the OpenAPI JSON from `/openapi/v1.json`, and save it as `openapi-doc.json` in the frontend project. Generate the SDK with:

```sh
npx @openapitools/openapi-generator-cli generate -i ./openapi-doc.json -g typescript-fetch -o ./api
```

Set the generated client `basePath` to the API origin (the origin plus any deployment prefix actually used by the API). Do not add `/api` unless the deployed reverse proxy explicitly mounts the API there. The email confirmation URL is generated as `{scheme}://{host}/auth/confirm-email`; it deliberately has no `/api` prefix.

## Transport, cookies, and authorization

- JSON uses camel-case property names. Enums are serialized as strings, e.g. `"Published"` and `"Student"`.
- Most endpoints return an `ApiResponse<T>` envelope: `{ "success": true, "data": ..., "error": null }`. Failures generally use `{ "success": false, "data": null, "error": { "code": "...", "message": "...", "details": ... } }`. Some authorization failures may have an empty `403` response. The certificate endpoint is raw `text/html`, not an envelope.
- Authentication is cookie-first: sign-in sets the access and refresh cookies. Requests from a separate frontend origin must use `credentials: "include"`; the API CORS policy allows credentials only for the configured frontend origin. The server accepts bearer tokens too, but browser CORS currently allows only the CSRF and Content-Type headers, so use cookies unless deployment CORS is also configured to allow `Authorization`.
- **Every POST, PUT, PATCH, and DELETE request requires CSRF validation**, including sign-in/sign-up. First call `GET /Auth/csrf`; it sets an HTTP-only CSRF cookie and returns `{ data: { requestToken: "..." } }`. Send that request token in `X-CSRF-TOKEN` on every mutating request. GET requests do not need the header. If validation fails, reacquire the token and retry only when safe.
- Treat `401` as unauthenticated/expired, `403` as authenticated but unauthorized, `404` as missing or inaccessible content, `409` as a state conflict, and `400` as validation/business input failure. API validation errors include a `details` map keyed by field.

### Roles and course access

The role names are `Student`, `Instructor`, `Moderator`, `Admin`, and `Root`. Public sign-up only permits `Student` and `Instructor`. Backend authorization remains authoritative; frontend role checks are for UI only.

| Action | Permission |
|---|---|
| Browse published courses and search categories | Anonymous |
| Read course/modules/lessons/assets/quizzes | Course owner, Admin, Moderator; or an actively enrolled Student when course and relevant content are Published |
| Edit course content, upload thumbnail/assets, create module/lesson/quiz | Owning Instructor |
| Delete course/assets | Owning Instructor; course deletion is blocked while enrollment records exist |
| Publish/unpublish course | Owner, subject to moderation/active-enrollment rules; Admin can unpublish |
| Enroll, record lesson completion, submit quiz, view own progress/certificate | Active Student; course must be visible and enrollment active |
| View enrolled-student progress | Owning Instructor |
| Admin dashboard and account/course management | Admin |
| Moderation workflow and banned-word management | Moderator or Admin; escalated report decisions are restricted to the assigned Admin |

`Root` is refused by course-content authorization and is not a substitute for `Admin`.

### Svelte client notes

The API contract and generated SDK do not change for Svelte. For a browser-based Svelte app:

- Keep the API client configured with `credentials: "include"`. Store the CSRF request token in app memory and add it to mutation headers; the CSRF cookie itself is HTTP-only.
- Keep identity and role data in Svelte app state after `/Auth/whoami`; use that state to gate navigation, but still handle API `401`/`403` responses. Do not put access credentials in `localStorage`.
- If this is SvelteKit with SSR, do not use a process-global user/auth store. Keep identity per request. Server-side requests do not automatically share the browser’s API cookies; either make authenticated calls in the browser or deliberately forward cookies/CSRF only to the configured API origin.
- For image/video endpoints, submit `FormData` and let the browser set the multipart `Content-Type` boundary. The upload fields are `profileImage`, `thumbnailImage`, or `file`, as specified below.
- The certificate endpoint returns HTML. Prefer rendering it in a sandboxed iframe for preview/print; avoid inserting arbitrary response strings with Svelte’s `{@html}`.

## Authentication and profile

All paths below are relative to the API base URL.

| Method and path | Use / permission | Request and result |
|---|---|---|
| `GET /Auth/csrf` | Before mutations | Returns the CSRF request token and sets its cookie. |
| `POST /Auth/signup` | Anonymous | `{ userName, firstName, lastName, email, password, confirmedPassword, role }`; role is `Student` or `Instructor`. Sends confirmation email. |
| `POST /Auth/signin` | Anonymous | `{ email, password, rememberMe }`; sets auth cookies. |
| `POST /Auth/refresh` | Existing refresh cookie | Rotates the session cookies. |
| `POST /Auth/signout`, `/Auth/signout-all-devices` | Authenticated | Ends current session or all sessions. |
| `POST /Auth/signout-device` | Authenticated | `{ refreshTokenFamilyId }`. |
| `GET /Auth/whoami` | Authenticated | Current user identity, role, and optional `avatarUrl`. |
| `POST /Auth/reset-password-intent` | Anonymous | `{ email }`; sends a frontend reset link. |
| `POST /Auth/reset-password` | Anonymous | `{ userId, token, newPassword, confirmedNewPassword }`. |
| `POST /Auth/resend-email-confirmation` | Anonymous | `{ email }`. |
| `GET /auth/confirm-email?UserId=…&Token=…` | Email link | Confirms the address and redirects to the frontend `/login?emailConfirmed=true`. Let the email link handle this navigation. |
| `GET /Me/info`, `PUT /Me/info` | Authenticated | Reads/updates `generalInfo`; instructors also submit `instructorProfile: { headline, bio, expertise }`. |
| `PUT /Me/avatar` | Authenticated multipart | Form field `profileImage`; returns the normal success envelope. The updated avatar is available through `/Auth/whoami` and `/Me/info`. |

## Course discovery and instructor authoring

| Method and path | Use / permission | Request and result |
|---|---|---|
| `GET /Courses?title=&category=&page=1&pageSize=20` | Public catalog | Only Published courses. Page size is at most 100. Items include `thumbnailUrl` and categories. |
| `GET /Categories?search=` | Category picker | Public; returns at most 100 categories. |
| `POST /Categories` | Instructor | `{ name }`; creates or returns a conflict for a duplicate normalized name. |
| `PUT /Categories/{categoryId}` | Admin (not Root) | `{ name }`. |
| `POST /Courses` | Instructor | `{ title, description, categoryIds? }`; creates a course. |
| `PUT /Courses/{courseId}` | Owning Instructor | `{ title, description, categoryIds? }`. |
| `PUT /Courses/{courseId}/thumbnail` | Owning Instructor, multipart | Form field `thumbnailImage`; JPEG/PNG image accepted and converted to WebP by the media service. Returns `{ courseId, thumbnailUrl }`. |
| `POST /Courses/{courseId}/publish`, `/unpublish` | Owner, or Admin for unpublish | State changes are subject to moderation holds and active-enrollment restrictions. |
| `POST /Courses/{courseId}/enrollments` | Student | Idempotently creates/reactivates enrollment; returns `{ courseId, studentId, enrollmentDate, status }`. |
| `GET /Courses/{courseId}/Modules` or `GET /Courses/{courseId}/Modules/{moduleId}` | Course reader | Modules include their own `quizzes` summary array. Use this to render each module’s quizzes after that module’s lessons; summaries are scoped to that module. |
| `POST /Courses/{courseId}/Modules` | Owning Instructor | `{ title, description, order }`. |
| `GET /Courses/{courseId}/Modules/{moduleId}/Lessons` or `GET .../Lessons/{lessonId}` | Course reader | Ordered lessons with title, description, content, status, and IDs. |
| `POST /Courses/{courseId}/Modules/{moduleId}/Lessons` | Owning Instructor | `{ title, description, content, order }`. |
| `GET /Courses/{courseId}/Modules/{moduleId}/Quizzes` | Course reader | Detailed quizzes for that module only. |
| `POST /Courses/{courseId}/Modules/{moduleId}/Quizzes` | Owning Instructor | Quiz payload below. |

Quiz creation payload:

```json
{
  "title": "Module review",
  "description": "Check your understanding",
  "passingPercentage": 70,
  "questions": [{
    "text": "Question text",
    "order": 0,
    "options": [
      { "text": "Correct choice", "isCorrect": true },
      { "text": "Other choice", "isCorrect": false }
    ]
  }]
}
```

Use at least one question, at least two options per question, and exactly one correct option per question. `passingPercentage` is `0..100`. Quiz read responses omit `isCorrect`; do not attempt to infer the answer key. A banned-word match places the new quiz on moderation hold, so it will not appear in the student module quiz list.

### Lesson assets

| Method and path | Permission | Request/result |
|---|---|---|
| `GET /Courses/{courseId}/Modules/{moduleId}/Lessons/{lessonId}/Assets` | Course reader | Ready assets include an expiring `url`, `urlExpiresAt`, type, content type, size, duration, and order. Fetch a fresh URL when expired; do not cache the response. |
| `POST .../Assets/images` | Owning Instructor | `multipart/form-data`, field `file`. |
| `POST .../Assets/videos` | Owning Instructor | `multipart/form-data`, field `file`. |
| `DELETE .../Assets/{assetId}` | Owning Instructor | Deletes asset metadata and media. |

Image and video upload accept limits/format validation in the media service; show `MEDIA_REJECTED` / `MEDIA_UPLOAD` failures to the user rather than assuming a successful upload.

## Student progress, quizzes, and certificate

| Method and path | Use / permission | Request and result |
|---|---|---|
| `POST /Courses/{courseId}/Modules/{moduleId}/Lessons/{lessonId}/completion` | Enrolled Student | Idempotently records completion; returns lesson ID and completion timestamp. |
| `GET /Courses/{courseId}/Progress/Me` | Enrolled Student | Course percentage plus per-module percentages and lesson-level `isCompleted`/`completedAt`. Only published modules/lessons count; an empty course reports 0%. |
| `GET /Courses/{courseId}/Progress/Certificate` | Enrolled Student | Returns raw `text/html` after all published lessons are completed, at least one published lesson exists, and the student has a complete passing attempt for every quiz published in a published module. A passing attempt must meet the quiz's current threshold. Otherwise returns `409` (`COURSE_NOT_COMPLETED` or `COURSE_QUIZZES_NOT_COMPLETED`). Use `response.text()` if the generated SDK assumes JSON. |
| `GET /Courses/{courseId}/Modules/{moduleId}/Quizzes/{quizId}` | Course reader | Quiz details and answer options, scoped to the route’s course and module. |
| `POST .../Quizzes/{quizId}/attempts` | Enrolled Student | Submit `{ "answers": [{ "questionId": "...", "optionId": "..." }] }`, with exactly one answer per question. Returns saved score, percentage, pass/fail, and per-answer correctness. |
| `GET .../Quizzes/{quizId}/attempts/me` | Enrolled Student | Current student’s attempt history for that quiz. |

Quiz attempt percentage is an integer; use `passed` for the pass/fail display. Correct answers are determined server-side.

## Instructor progress

`GET /Courses/{courseId}/Progress/Students` is available only to the owning Instructor. It returns active enrollees with student name, course completion percentage, and per-module completion rates. Progress percentages count published lessons only.

## Admin dashboard

All `/Admin/...` endpoints require the `Admin` role.

| Method and path | Use / request |
|---|---|
| `GET /Admin/dashboard` | Platform totals and recent activity (default 30-day activity window). |
| `GET /Admin/reports/platform?from={ISO-date}&to={ISO-date}` | Date-bounded user/course/enrollment/completion/quiz/report activity. Range is at most 366 days and cannot end in the future. |
| `GET /Admin/users?search=&status=&role=&page=1&pageSize=20` | Paginated user list with role, status, courses, enrollments, and open-report counts; page size max 100. |
| `PATCH /Admin/users/{userId}/status` | `{ status: "Active" \| "Disabled", reason? }`; disabling requires a reason and revokes refresh sessions. Cannot modify self, Admin, or Root through this endpoint. |
| `DELETE /Admin/users/{userId}` | Soft-disables an eligible account; it does not delete user data. |
| `GET /Admin/courses?search=&status=&instructorId=&page=1&pageSize=20` | Paginated course list with instructor, enrollment, content, and report counts. |
| `PATCH /Admin/courses/{courseId}/status` | `{ status: "Draft" \| "Published" \| "ModerationHold", reason? }`; open moderation reports block publish/restore; active enrollments block moving a published course to Draft. |
| `PATCH /Admin/modules/{moduleId}/status` | `{ status: "Draft" \| "Published" \| "ModerationHold", reason? }`; open reports block publishing/restoring. A module is visible only when its course is published too. |
| `PATCH /Admin/lessons/{lessonId}/status` | `{ status: "Draft" \| "Published" \| "ModerationHold", reason? }`; open reports block publishing/restoring. A lesson is visible only when its module and course are published too. |
| `GET /Admin/moderators`, `POST /Admin/create-moderator`, `DELETE /Admin/delete-moderator/{moderatorId}` | Existing moderator management. |

Dashboard report arrays are `{ name, count }`. Recent activity is capped by the API and includes action, target, actor, and timestamp. Account deletion is intentionally a soft-disable.

## Moderation

| Method and path | Permission | Use |
|---|---|---|
| `POST /reports` | Authenticated | `{ contentType, contentId, reason, description? }`; `contentType` is Course, Module, Lesson, Quiz, QuizQuestion, or QuizOption. |
| `GET /moderation/alerts?unreadOnly=true` | Moderator | Moderator’s durable report alerts. |
| `POST /moderation/alerts/{alertId}/read` | Moderator | Mark own alert read. |
| `GET /moderation/reports`, `GET /moderation/reports/{reportId}` | Moderator/Admin | Moderators see open unassigned or self-assigned cases; admins see cases escalated to them. |
| `POST /moderation/reports/{reportId}/claim` | Moderator | Claims an open, unassigned case. |
| `POST /moderation/reports/{reportId}/escalate` | Assigned Moderator | `{ adminId }`; sends a durable alert to the selected Admin. |
| `POST /moderation/reports/{reportId}/resolve` | Assigned Moderator or assigned Admin | `{ reason: "Resolved" \| "Spam" \| "Other", note? }`. Admins must provide a decision note. |
| `GET /moderation/admin-alerts?unreadOnly=true`, `POST /moderation/admin-alerts/{alertId}/read` | Admin | Escalation inbox and mark-read. |
| `GET /moderation/banned-words`, `POST /moderation/banned-words`, `DELETE /moderation/banned-words/{wordId}` | Moderator/Admin | Manage database-backed banned words/phrases. |

Expect `409` for invalid/concurrent report transitions. Automatic text matches create reports and hold the matched content; do not treat a held item as available for student display.

## Recommended end-to-end flows

### Student

1. On app start, call `GET /Auth/csrf`, configure cookie credentials and the CSRF header, then call `GET /Auth/whoami`. A `401` means show sign-in; use `POST /Auth/signin` to establish the session.
2. Browse `GET /Courses` and `GET /Categories`; enroll with `POST /Courses/{courseId}/enrollments`.
3. Load modules, then lessons for each module. Render that module’s quiz summaries after its lessons. Fetch quiz details only when opening a quiz.
4. After a lesson is finished, post its completion. Refresh `GET /Courses/{courseId}/Progress/Me` to update lesson, module, and course progress.
5. Submit quiz answers and display the returned score, percentage, pass/fail, and per-answer feedback. Quiz attempts do not count toward the course completion percentage.
6. Once every published lesson is complete and every published quiz has a passing attempt, request the certificate and treat the response body as printable/renderable HTML.

### Instructor

1. Create a course, add modules, then add lessons in display order. Upload the course thumbnail and lesson assets separately; use returned/public URLs for display.
2. Add quizzes to the module they assess. The module response includes quiz summaries; its quiz-list endpoint returns detailed questions and options for that module only.
3. Use the course progress Students endpoint to view active enrollees’ module/course completion rates.
4. If content is automatically flagged, it is held from student view pending moderation; show its status and do not assume publishing succeeded.

### Moderator and Admin

Moderators poll/read their alert inbox, open and claim an available report, then either resolve it or escalate it to a selected Admin. Escalation moves the report into that Admin’s queue and creates an Admin alert. Admins review only cases assigned to them and must include a decision note when resolving. Refresh queues after every state change; stale or competing transitions return `409`.

Admins use the dashboard and paginated user/course lists for operations. Account disable is a soft-disable and revokes refresh sessions. Course state changes can be rejected when open reports or active enrollments conflict with the requested state.

## Suggested frontend integration order

1. Generate the SDK and configure API origin plus `credentials: "include"`.
2. Add a request middleware/wrapper that gets `/Auth/csrf` and attaches `X-CSRF-TOKEN` to every mutation.
3. Implement sign-up/sign-in and session refresh/sign-out, then load identity from `/Auth/whoami`.
4. Build catalog/enrollment and role-gated instructor course authoring.
5. Render modules in order, then lessons and that module’s quizzes; implement completion, progress, quiz attempts, and certificate response handling.
6. Add Admin and Moderator routes as role-gated dashboard areas. Continue enforcing server responses as the source of truth when an action is forbidden or a state transition conflicts.
