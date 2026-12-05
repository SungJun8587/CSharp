# Stage 8A offline bootstrap and recovery

Apply after gateway_entry. BootstrapReleasedAsync now supports existing saved legacy players lacking a version row. It still refuses missing players, managed characters and nonzero versions. It is an offline-only API; do not invoke during legacy gameplay.

Operations/RecoverUnexposedOwnership.sql is a manual recovery operation, not an automatic migration. Stop/fence every producer, replay journals, back up and verify that the exact reservation never admitted a player. Set the four session variables described in the script. Affected rows must be one; zero means no recovery occurred. Active and Releasing are deliberately excluded. The next reservation increments the epoch. No player snapshot is overwritten.

Startup guard remains unchanged. No automatic bootstrap of unsaved characters, live recovery, or production activation. Compile and MySQL execution not verified in this environment.
