# Security Policy

## Reporting a vulnerability

Please do not open a public issue for a security problem, and do not post details
in a pull request.

Report it privately through GitHub instead:

1. Go to the Security tab of this repository.
2. Choose "Report a vulnerability" to open a private advisory.

If you do not see that button, open an issue that says only that you found a security
problem, without any details. We then agree on a private way.

Please include:

- What the problem is and how serious you think it is
- Steps to reproduce it
- The affected file or feature if you know it

You will get a reply as soon as possible. Please give a reasonable amount of time
for a fix before you share the details publicly.

## Scope

This project is a desktop shell. The desktop itself runs with the normal rights of
the user. The part that starts it and watches over it is started by a scheduled task
with administrator rights, from a folder in the user's own profile. Other programs of
the same user can write into that folder. This is known. Ideas for a better way are
welcome.

Reports that are most useful include:

- Code that could run with higher privileges than intended
- Handling of the optional Google OAuth credentials
- Anything that could let untrusted input run code or change system settings,
  such as a file that is only looked at, a news feed or a notification

Thank you for helping keep the project safe.
