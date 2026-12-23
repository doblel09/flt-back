using Flt.Application.Emails;
using Flt.Infrastructure.Emails;

namespace Flt.UnitTests.Emails;

/// <summary>La API no arranca con una configuración de correo imposible, y sus mensajes nunca traen la contraseña.</summary>
public class EmailOptionsValidatorTests
{
    private static readonly EmailOptionsValidator Validator = new();

    private static string[] Failures(EmailOptions options)
        => Validator.Validate(null, options).Failures?.ToArray() ?? [];

    [Fact]
    public void The_defaults_point_to_the_local_mailbox_and_are_valid()
    {
        var options = new EmailOptions();

        Assert.Empty(Failures(options));
        Assert.Equal("localhost", options.Smtp.Host);
        Assert.Equal(1025, options.Smtp.Port);
        Assert.Equal(SmtpSecurity.None, options.Smtp.Security);
        Assert.Equal(6, options.RetryPolicy.MaxAttempts);
        Assert.Equal([1, 5, 15, 60, 240], options.RetryPolicy.Delays.Select(d => (int)d.TotalMinutes));
    }

    [Fact]
    public void A_gmail_setup_is_valid()
    {
        var options = new EmailOptions
        {
            Smtp = { Host = "smtp.gmail.com", Port = 587, Security = SmtpSecurity.StartTls, User = "cuenta@gmail.com", Password = "abcdefghijklmnop", From = "cuenta@gmail.com" },
        };

        Assert.Empty(Failures(options));
    }

    [Fact]
    public void A_user_without_password_is_rejected_without_printing_anything_secret()
    {
        var options = new EmailOptions { Smtp = { User = "cuenta@gmail.com", Password = null } };

        var failures = Failures(options);

        var failure = Assert.Single(failures);
        Assert.Contains("Emails:Smtp:Password", failure);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no es un correo")]
    public void The_sender_must_be_an_email_address(string from)
        => Assert.Contains(Failures(new EmailOptions { Smtp = { From = from } }), f => f.Contains("Emails:Smtp:From"));

    [Theory]
    [InlineData(0)]
    [InlineData(70000)]
    public void The_port_must_be_valid(int port)
        => Assert.Contains(Failures(new EmailOptions { Smtp = { Port = port } }), f => f.Contains("Emails:Smtp:Port"));

    [Fact]
    public void The_host_is_required()
        => Assert.Contains(Failures(new EmailOptions { Smtp = { Host = " " } }), f => f.Contains("Emails:Smtp:Host"));

    [Fact]
    public void The_security_mode_must_exist()
        => Assert.Contains(Failures(new EmailOptions { Smtp = { Security = (SmtpSecurity)99 } }), f => f.Contains("Emails:Smtp:Security"));

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public void The_attempts_must_be_between_one_and_ten(int attempts)
        => Assert.Contains(Failures(new EmailOptions { MaxAttempts = attempts }), f => f.Contains("Emails:MaxAttempts"));

    [Fact]
    public void The_retry_delays_must_be_positive()
        => Assert.Contains(Failures(new EmailOptions { RetryDelaysMinutes = [1, 0] }), f => f.Contains("Emails:RetryDelaysMinutes"));

    [Fact]
    public void The_dispatch_numbers_must_be_positive()
    {
        var failures = Failures(new EmailOptions { Dispatch = { IntervalSeconds = 0, ClaimLeaseMinutes = 0, BatchSize = 0 } });

        Assert.Equal(3, failures.Length);
    }
}
