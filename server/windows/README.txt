RATIONAL LIVE - TRY IT ON YOUR OWN PC AND PHONE
===============================================

You need a Windows 10 or 11 PC (64-bit) and an Android phone on the SAME Wi-Fi network.
.NET does not have to be installed.

IMPORTANT: this test version does not show push notifications. Messages appear inside
the app: open it, or pull the list down to refresh. Real pushes need the Expo and
Firebase accounts, see PUSH-SETUP.md in the GitHub repository.


A. START THE SERVER ON THE PC
-----------------------------
1. Right-click the downloaded zip file, choose Properties, tick "Unblock" if it is
   shown, and press OK.
2. Right-click the zip file, choose "Extract All", for example to C:\RationalLive.
   Do not run it from inside the zip.
3. Double-click start-server.cmd.
   If Windows says "Windows protected your PC", choose More info > Run anyway.
   (The program is not signed with a certificate.)
4. If the Windows Firewall asks, allow access on PRIVATE networks.
5. The window shows the server address, for example  192.168.1.10:5243
   Write it down, and leave the window open. Closing it stops the server.

To check it, open  http://localhost:5243/health  in the PC's browser. It must say: ok


B. ADD A CUSTOMER
-----------------
1. Double-click manage.cmd (the server must be running).
2. Choose 1 and enter a username, a password of at least 8 characters and a name.


C. INSTALL THE APP ON THE PHONE
-------------------------------
1. Copy RationalLive-test.apk to the phone: by USB cable, by e-mail to yourself, or
   through Google Drive.
2. On the phone, open the Files app and tap RationalLive-test.apk.
3. Android asks to allow installing from this source. Tap Settings, turn on
   "Allow from this source", go back, and tap Install.
   If Play Protect warns about an unknown app, choose to install anyway.
   (It appears because the app does not come from the Play Store.)
4. Open Rational Live. Enter the server address from step A5 and the username and
   password from step B2, and tap Log in.


D. SEND A MESSAGE
-----------------
1. In manage.cmd choose 3 and enter the username, a title and a message.
   "Phones registered for push: 0" is normal in this test version.
2. In the app, pull the list down. The message is there.


IF THE PHONE SAYS "CANNOT REACH THE SERVER"
-------------------------------------------
- Open  http://<server address>/health  in the phone's browser. If it does not say ok,
  the problem is the network or the firewall, not the app.
- Is the phone on Wi-Fi and not on mobile data? Guest Wi-Fi networks often block this.
- Is the PC's network set to Private? (Windows Settings > Network & internet >
  your network > Private network)
- Allow the port: open PowerShell as administrator and run
    New-NetFirewallRule -DisplayName "Rational Live" -Direction Inbound -Protocol TCP -LocalPort 5243 -Action Allow -Profile Private
- The PC's address can change after a restart. start-server.cmd shows the current one;
  log out in the app to enter it.


FILES THAT MATTER
-----------------
admin-key.txt       Created on the first start. SECRET: it allows sending to all customers.
rational-live.db    Customers and messages. Back it up; delete it to start from zero.

This setup is for testing on your own network only, because it does not use HTTPS.
Do not open port 5243 to the internet.
