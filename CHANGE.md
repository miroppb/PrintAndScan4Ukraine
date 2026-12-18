v. 1.8.2.12

- Focus Sender Name immediately after scanning a new package, even when Scan New was opened from Weight

v. 1.8.2.11

- Keep the caret in place when History replaces the sender name
- Focus Sender Name after a scan, but never steal focus from another field being edited

v. 1.8.2.10

- Remove the remaining legacy API-key code from the client
- Log the full exception chain with a correlation id for unexpected errors
- Add request correlation ids and structured request logging on the server
- Measure startup, initial sync, and search timings
- Virtualize the package list, add accessibility labels, and clarify offline mode
- Add shared test fakes and view-model tests for saves, exports, selection races, and the offline cache

v. 1.8.2.9

- Fix focus jumping back to the sender name after reusing a package from History
- Retry idempotent API reads after a dropped keep-alive connection
- Server: require device-bound sessions; legacy API keys are no longer accepted
- Server: add an admin device-reset endpoint, rate-limit logins, and cap request size
- Server: return generic errors instead of database details and initialize connections safely
- Server: use the connection pool for exports, add versioned migrations with performance indexes, and cache successful auth lookups
- Add server tests (pytest) and ruff linting

v. 1.8.2.8

- Show a loading spinner while History is queried, while Enter saves a package, and on the Scan New/Shipped/Arrived/Delivered windows
- Autosave keeps running in the background without the spinner, so it never blocks input

v. 1.8.2.7

- History shows one row per receiver (the newest shipment) with a ×N badge instead of every past shipment to the same address
- Receiver matching uses address, phone and recipient name, ignoring case and surrounding spaces
- Search still returns every matching package; only History collapses duplicates

v. 1.8.2.6

- Fix a null reference when a key is pressed while focus is on a non-input control in the Scan window
- Retry package saves after a dropped connection instead of leaving the attempt failed
- Treat a cancelled save as a non-error instead of showing the offline dialog
- Fix the server update handler masking database connection errors

v. 1.8.2.5

- Show the running version in the Print/Scan window title bar
- Add Tools -> Redownload Current Update when the application is started with Shift held
- Architecture hardening: dependency injection, dialog/file/update services, async commands, API DTO mapping, package-ID validation service, and cancellation support

v. 1.8.2.1

- Fix a crash when opening the Scan, Search, or Report windows caused by the loading animation using a working-directory-relative path (it is now embedded)
- Fix inverted package ID validation and normalize scanned IDs to lowercase
- Move client configuration from Secrets.cs to appsettings.json, with per-user overrides
- Ensure barcode.ico is included in the published output

v. 1.8.2.0

- Replace the unauthenticated API-key handout with a device-bound login and short-lived session keys
- Keep full backwards compatibility with the existing long-lived API key during migration
- Refresh expired session keys silently, including after sleep/hibernate or Windows unlock

v. 1.8.1.0

- Fix offline crash paths, dirty tracking, and failed syncs clearing the cache
- Stop canceled exports from removing packages and propagate insert/status failures
- Debounce package-ID validation, fix report contents/status selection, and reduce save races
- Make cache writes atomic and avoid cross-thread collection updates

v1 1.8.0.6

- Fixed Search text being cut off

v. 1.8.0.5

- Redesign Search Selection and Search Results windows and add a loading state
- Show Delivery status in search results
- Accept short package numbers when searching (123456789 becomes cv123456789us)
- Fix search edge cases and prevent duplicate searches
- Move app settings to %AppData% with migration from the old location
- Apply the saved language before windows are created
- Show a loading overlay during the initial full package sync

v. 1.8.0.1

- Fix cache file write contention and clarify missing API key on unauthorized server-date call

v. 1.8.0.0

Improve package sync performance and add local cache

- Enable gzip compression for API responses
- Bulk-update package collection to reduce UI churn
- Avoid full reload after scanning a new package
- Add delta sync endpoint and client support
- Cache packages locally for instant startup
- Fix heartbeat authorization and datetime handling

v. 1.7.3.0

- Fix for Content List clearing

v. 1.7.2.0

- Attempt to fix cursor jumping, again
- History Window, press Enter to close without selecting anything
- Cosmetic fixes

v. 1.7.1.17

- Changed Recipient_Contents to be an ObservableCollection instead of List. This should help with crashing in the Contents grid

v. 1.7.1.16

- When Trimming parts of a Package, remove empty Contents

v. 1.7.1.15

- When verifying, duplicates don't count

v. 1.7.1.14

- Verify Packages window to see if the scanned packages are in the database or missing

v. 1.7.1.13

- Another attempt to fix cursor jumping

v. 1.7.1.12

- Searching History only searches by sender name

v. 1.7.1.5-11

- Another attempt to fix cursor jumping

v. 1.7.1.4

- Attempt to fix cursor jumping to first position while updating
- Refactored how language locale is saved (appsettings)

v. 1.7.1.3

- Try not to crash when searching for previous packages

v. 1.7.1.2

- Changed logging to correctly store exceptions

v. 1.7.1.1

- Search in History window

v. 1.7.1.0

- Trying to fix crashing (no catch on throw during api calls)
- Pressing Enter on Sender Name now opens the History window
- Partial searching from Sender Name is possible, and accepting a past shipment will replace the Sender Name

v. 1.7.0.12

- Fixed textbox binding
- Pressing Enter from Search won't start new package

v. 1.7.0.11

- Focusing Value and Weight textboxes selects-all textbox

1.7.0.10

- Trims package's strings when saving
- Auto-focus to Sender Name after scanning new

v. 1.7.0.9

- Double-clicking history then cancelling still copied over history

v. 1.7.0.8

- Copy over Sender Phone from History

v. 1.7.0.7

- Phone Number Validation Update

v. 1.7.0.6

- Copy over Sender Address from History

v. 1.7.0.5

- Sort packages by package ID when exporting (can't believe took me this long)
- Cosmetic updates
- Phone Number Length validation
- Focus Sender Name after showing History
- History shows Recipient Phone Number
- Other minor fixes

v. 1.7.0.4

- Lowering the pause between printing

v. 1.7.0.3

- Fixed issue with print-pauses happening at the wrong spot

v. 1.7.0.2

- Fixed issue with Printers not loading on the Print window

v. 1.7.0.1

- Cosmetical changes
- Translation updates
- Ability to edit a previously-shipped items, and re-export

v. 1.7.0.0

- Re-themed the entire application. More modern?
- Removed dependency on MySql/Dapper
- Minor bug fixes
- Added window to find Recipients with matching Numbers
- Changed logging mechanism

v. 1.6.0.2

- Fixed bug that would cause application to crash if logging database was unreachable

v. 1.6.0.1

- Send current date with heartbeat

v. 1.6.0.0

- Massive update, in the sense that I've moved every DB call to an API
- Created integration testing for the Package API calls. Not for Main, because there's only 2

v. 1.5.9.0

- Attempting to use SSL for Mysql (long overdue)
- Added a manual update button under Tools
- Check for update at start, and prevent usage if out of date

v. 1.5.8.6

- Incremental updates to packages
- Hopefully fixed logging :)

v. 1.5.8.4-5

- Minor updates. Reworked logging library :shrug: Trying to handle logs not uploading

v. 1.5.8.2-3

- Temporarily upload only top 100 records to log (fixed libmiroppb not finding the correct dir)

v. 1.5.8.1

- Logs weren't being uploaded

v. 1.5.8.0

- When Marking as Arrived, exports the packages to an Excel spreadsheet

v. 1.5.7.3

- Added Package ID to Search Window

v. 1.5.7.2

- Fixed some bugs in the search window

v. 1.5.7.1

- Added Sender/Recipient Phones to Search window

v. 1.5.7.0

- When exporting, the file is uploaded to the database

v. 1.5.6.12

- Fixed bug that was causing User info to get removed from the database

v. 1.5.6.11

- When Scanning as ship/arrive/deliver, the Done button is disabled while sending and exporting
- Added a heartbeat, to check into the database
- Added some more logging throughout the application
- Trying to resolve the log file not uploading when it's too large

v. 1.5.6.10

- Fixed a bug where the new package ID wasn't being saved in some cases

v. 1.5.6.9

- Prevent saving if package ID is empty.

v. 1.5.6.8

- Fixed a bug where while adding a new package, application didn't save the new package
- When scanning an existing package, list now scrolls to the selected item

v. 1.5.6.7

- When editing package IDs and scanning new, prompt when adding a new and not while searching
- When editing package IDs, checks format, and prompts if not in correct format

v. 1.5.6.6

- Added some more logging in various spots
- Check if system time is different from the server time, and prompt user to resync

v. 1.5.6.5

- Wasn't logging the package ID change in the right spot

v. 1.5.6.4

- Fixed Regex that was matching new package IDs

v. 1.5.6.3

- Fixed some bugs with the new ability to change package IDs.
- Re-enabled time resyncing when Window opens

v. 1.5.6.2

- Fixed bug that caused application to close if search-selected package isn't on the list

v. 1.5.6.1

- Added ability to double-click package in search to open it in Main-Window
- Ability to Search Archive or not

v. 1.5.6.0

- Added a Search Window, where the user can search by Package ID or by Sender's Name
- Fixed a bug when changing Package IDs
- Fixed a bug on the History Window, where the main package would get updated when the user clicked an old package but then X-closed the window
- Increased the digit count from 7 to 9 on labels

v. 1.5.5.3

- Added ability to change Package ID (with permission)

v. 1.5.5.2

- No change

v. 1.5.5.1

- Attempt to detect if computer is going to sleep, and to stop/restart timers

v. 1.5.5.0

- Added ability to scan mulitple packages into the database.
- When typing a new barcode to enter, the barcode is now visibile (for entering manually)

v. 1.5.4.1

- When Shipping packages, for those that are missing from the list, a document gets genarated with last status updates
- When printing labels, added validation for the starting and ending numbers to be 1000000 < x < 9999999
- When printing labels, added a button to cancel printing (needs further testing).

v. 1.5.4.0

- Added more options to allow exporting to excel using specific dates and statuses.
- Package updates

v. 1.5.3.7

-  Added some messages before exporting, explaining what's about to happen, and asking if user wants to continue

v. 1.5.3.6

- Regex that was checking the package format, didn't check for ending. Fixed

v. 1.5.3.5

- Added more info to the message when scanned package number isn't in correct format

v. 1.5.3.4

- Fixed list of barcodes scanned not being reset
- Added Delivery to Excel, showing checkmark when Delivery is checked

v. 1.5.3.3

- Added 2 small logs, for debuging issues

v. 1.5.3.2

- Added Delivery Checkbox
- Detects Russian language on PC, and prompts to switch if current language is English

v. 1.5.3.1

- Removed redundant log when showing history
- When saving Removed records, don't log everything, just the IDs
- libmiroppb.UploadLog fixed not trimming space at the beginning

v. 1.5.3.0

- Moved Excel table down 5 rows, to add extra info on top
- Now checks to make sure new package IDs start correctly (previously didn't check beginning)

v. 1.5.2.9

- Error when unable to insert access into db
- Separated Save and ExecuteSave (button) to show a message when saving manually

v. 1.5.2.8

- Moving towards a better MVVM model

v. 1.5.2.7

- Print Button turned out to not be implemented :D

v. 1.5.2.5

- Fixed error during exporting to excel

v. 1.5.2.4

- One single ? can make the difference :D
- DapperPlus is now gone

v. 1.5.2.3

- Dapper Contrib doesn't like Package.cs

v. 1.5.2.2

- Stopped using DapperPlus again...

v. 1.5.2.1

- Reverted back to DapperPlus for now

v. 1.5.2.0

- Removed DapperPlus and started using Dapper.Contrib
- Added some more translations (to Mark As Shipped Window)
- Mark As Shipped checks which packages were scanned but aren't on list

v. 1.5.1.2

- Updated packages

v. 1.5.1.1

- Reverted Add New code
- Added more specification to Verify If Exists

v. 1.5.1.0

- Double-check package number before inserting New
- Checks format CV#######US before inserting

v. 1.5.0.12

- Logging doesn't delete files for some reason

v. 1.5.0.11

- Testing for potential cause for a freeze
	- Stopped logging list of packages in beginning

v. 1.5.0.10

- Still trying to minimize saving to db
- Trying to make logs more clear :)

v. 1.5.0.9

- Trying to minimize redunadant saves
- Main window shows version number
- Upon connection, saves version number to db

v. 1.5.0.8

- Previous change wasn't actually implemented :)

v. 1.5.0.7

- Not save list of packages during refresh to log

v. 1.5.0.6

- Bug fixes, more-or-less
- Swapped spots of Value and Weight

v. 1.5.0.5

- Fixed no access being set

v. 1.5.0.4

- Translation fix for sender

v. 1.5.0.3

- Users can always open Scan now, but then fields are hidden depending on their access
- Fixed bug with Address fields
- Removed the package refresh for current package for now

v. 1.5.0.2

- If the user has no access, or is offline, the application won't allow them to continue.
- Application will save the computer name if it doesn't exist in the user's table

v. 1.5.0.1

- Removed exporting from Delivered screen

v. 1.5.0.0

- Massive update
- Moved status updates to separate table
- Added ability to mark packages that have arrived and were delivered
- Added access to application by computer name
	- If you don't have any access, the main Print/Scan buttons are disabled
	- Types: None, SeeSender, EditSender, EditRecipient, AddNew, Ship, Arrive, Deliver, Print(Labels)
	- Could be used to separate different 
- Moved some Menu items around to be more intuative and not hard-to-find
- Ability to Export packages that were shipped but haven't arrived
- Fixes to hiding some fields that were showing wrong text when a package wasn't selected
	-TODO: Still need to fix the status not updating when changing language

v. 1.4.5.1

- Prevent duplicates from being scanned as shipped

v. 1.4.5.0

- Moved statuses to separate table, to make any updates be tracked

v. 1.4.0.0

- Added Localization (Russian)
- Prevent duplicate records from being added
- Save in strategic places, to lower the amount of data being sent
- Refreshes content in background if it was updated in the db/other instances

v. 1.3.0.5

- Changed url for db

v. 1.3.0.4

- If initial loading of packages fails, logs attempt

v. 1.3.0.3

- Added logging to Print window
- Checks for updates at start of the Scan window

v. 1.3.0.2

- Changed MySql.Data to MySqlConnector

v. 1.3.0.1

- Updates to Updater and EPPlus
- Added some more logging
- Allowing only one instance to be opened

v. 1.3.0.0

- Implemented a history window, to search for previous shipments from a sender

v. 1.2.5.3

- Upload logs when closing the main window

v. 1.2.5.1

- Resized Sender Address box
- While typing an address, prevent the Scan New window from opening
- If Scan New window was opened, but nothing was entered, application doesn't insert/reload the list

v. 1.2.5.0

- Fixed Contents being empty after new update
- Made sure that Package ID isn't an empty string

v. 1.2.0.0

- Made Phone/Weight/Value default to blank fields
- Reworked the Print Window

v. 1.1.1.1

- Fixed Cost/Value

v. 1.1.1.0

- Fixed not inserting new

v. 1.1.0.0

- Fixed not updating after shipping

v. 1.0.9.0

- Trying to fix Marking as Shipped

v. 1.0.8.1

- Fixed Date formatting in Excel

v. 1.0.8.0

- Changed exporting to Russian

v. 1.0.6.0 - 1.0.7.0

- Fixed Export	
- Changed Cost to Value

v. 1.0.5.1

- Fixed list Selection

v. 1.0.5.0

- Fixed pressing Enter on list

v. 1.0.4.1

- Fixed saving before New

v. 1.0.4.0

- Fixed online check