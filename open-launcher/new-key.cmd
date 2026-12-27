@echo off
rem Creates the key that signs new launcher versions. Needed only once.
call "%~dp0sign.cmd" new %*
