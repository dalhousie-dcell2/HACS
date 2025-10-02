using HACS.Core;
using MailKit.Net.Smtp;
using MimeKit;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using Utilities;

namespace HACS.Components
{
	public struct AlertMessage
	{
		public string Subject;
		public string Message;
		public AlertMessage(string subject, string message)
		{ Subject = subject; Message = message; }
	}

	public class AlertManager : HacsComponent
	{
		#region Component Implementation

		[HacsStart]
		protected virtual void Start()
		{
			Stopping = false;
			alertThread = new Thread(AlertHandler) { Name = $"{Name} AlertHandler", IsBackground = true };
			alertThread.Start();
		}

		[HacsStop]
		protected virtual void Stop()
		{
			Stopping = true;
            alertSignal.Set();
            stoppedSignal.WaitOne();
		}

        ManualResetEvent stoppedSignal = new ManualResetEvent(true);
        public bool Stopped => stoppedSignal.WaitOne(0);
        protected bool Stopping { get; set; }

        #endregion Component Implementation

        [JsonProperty, DefaultValue(1440)] public int MinutesToSuppressSameMessage { get; set; } = 1440;
		[JsonProperty] public string LastAlertMessage { get; set; }
		[JsonProperty] public ContactInfo ContactInfo { get; set; }
		[JsonProperty] public SmtpInfo SmtpInfo { get; set; }

		// alert system
		protected Queue<AlertMessage> QAlertMessage = new Queue<AlertMessage>();
		protected Thread alertThread;
		protected AutoResetEvent alertSignal = new AutoResetEvent(false);
		protected Stopwatch AlertTimer = new Stopwatch();

		public void PlaySound() => Notice.Send("PlaySound", Notice.Type.Tell);
		public HacsLog EventLog;

		public void Alert(string subject, string message)
		{
			if (message == LastAlertMessage && AlertTimer.IsRunning && 
                AlertTimer.Elapsed.TotalMinutes < MinutesToSuppressSameMessage)
				return;

			string date = $"({DateTime.Now:MMMM dd, H:mm:ss}) ";
			EventLog.Record(subject + ": " + message);
			AlertMessage alert = new AlertMessage(date + subject, message);
			lock (QAlertMessage) QAlertMessage.Enqueue(alert);
			alertSignal.Set();

            PlaySound();
			LastAlertMessage = message;
			AlertTimer.Restart();
		}

		protected void AlertHandler()
		{
            stoppedSignal.Reset();
			try
			{
				AlertMessage alert;
				while (!Stopping)
				{
                    while (QAlertMessage.Count > 0)
                    {
                        lock (QAlertMessage) alert = QAlertMessage.Dequeue();
                        SendMail(alert.Subject, alert.Message);
						Utility.WaitFor(() => Stopping, 300000, 500); // Always wait at least 5 minutes between messages.
                    }
                    alertSignal.WaitOne(500);
				}
			}
			catch (Exception e) { Notice.Send(e.ToString()); }
            stoppedSignal.Set();
		}

		public void clearLastAlertMessage()
		{ LastAlertMessage = ""; AlertTimer.Stop(); }

		string getEmailAddress(string s)
		{
			int comment = s.IndexOf("//");
			return (comment < 0) ? s : s.Substring(0, comment).Trim();
		}

		protected void SendMail(string subject, string message)
		{
			try
			{
                var To = new List<MailboxAddress>();
                ContactInfo?.AlertRecipients?.ForEach(line =>
                {
                    var a = getEmailAddress(line);
                    if (a.Length > 0) To.Add(new MailboxAddress(a, a));
                });
                if (To.Count == 0) return;      // no recipients

				var mail = new MimeMessage();
				mail.From.Add(new MailboxAddress(Name, SmtpInfo.Username));
				mail.Subject = subject;
				mail.Body = new TextPart(MimeKit.Text.TextFormat.Plain)
				{
					Text = $"{message}\r\n\r\n{DateTime.Now}\r\n{ContactInfo.SiteName}\r\n{ContactInfo.PhoneNumber}"
                };
                To.ForEach(a => mail.To.Add(a));

				using (var client = new SmtpClient())
                {
					client.ServerCertificateValidationCallback = (l, j, c, m) => true;
					client.Connect(SmtpInfo.Host, SmtpInfo.Port/*, MailKit.Security.SecureSocketOptions.SslOnConnect*/);
					//client.AuthenticationMechanisms.Remove("XOAUTH2");
					client.Authenticate(SmtpInfo.Username, SmtpInfo.Password);
					client.Send(mail);
					client.Disconnect(true);
				}
			}
			catch (Exception e) { Notice.Send(e.ToString()); }
		}
	}
}
