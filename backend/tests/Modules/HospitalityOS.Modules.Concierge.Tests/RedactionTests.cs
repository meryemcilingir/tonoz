using HospitalityOS.Modules.Concierge.Ai;

namespace HospitalityOS.Modules.Concierge.Tests;

/// <summary>
/// Task 4.3 (A6): multilingual personal data is replaced before any provider sees a guest's words, and put back for staff.
/// </summary>
public sealed class RedactionTests
{
    private static readonly string[] _guest = ["Ayşe", "Yılmaz", "ayse.yilmaz@example.com", "+90 532 123 45 67"];

    [Theory]
    [InlineData("Write to anna.schmidt@example.de please", "anna.schmidt@example.de", "[EMAIL_1]")]
    [InlineData("Beni +90 532 123 45 67 numaradan arayın", "+90 532 123 45 67", "[PHONE_1]")]
    [InlineData("Rufen Sie mich unter 030 1234567 an", "030 1234567", "[PHONE_1]")]
    [InlineData("Мой телефон +7 912 345-67-89", "+7 912 345-67-89", "[PHONE_1]")]
    [InlineData("رقمي +971 50 123 4567", "+971 50 123 4567", "[PHONE_1]")]
    [InlineData("Card 4111 1111 1111 1111, please charge it", "4111 1111 1111 1111", "[CARD_1]")]
    [InlineData("Passport U12345678", "U12345678", "[ID_1]")]
    [InlineData("IBAN: TR33 0006 1005 1978 6457 8413 26", "TR33 0006 1005 1978 6457 8413 26", "[IBAN_1]")]
    [InlineData("Überweisung an DE89 3704 0044 0532 0130 00", "DE89 3704 0044 0532 0130 00", "[IBAN_1]")]
    [InlineData("My name is Anna Schmidt and I need towels", "Anna Schmidt", "[NAME_1]")]
    [InlineData("Ich heiße Jürgen Müller", "Jürgen Müller", "[NAME_1]")]
    [InlineData("Benim adım Mehmet Öz, havlu lazım", "Mehmet Öz", "[NAME_1]")]
    [InlineData("Меня зовут Иван Петров", "Иван Петров", "[NAME_1]")]
    [InlineData("اسمي أحمد علي", "أحمد علي", "[NAME_1]")]
    [InlineData("Send it to 221 Baker Street please", "221 Baker Street", "[ADDRESS_1]")]
    [InlineData("Meine Adresse ist Hauptstraße 5", "Hauptstraße 5", "[ADDRESS_1]")]
    [InlineData("Adresim Atatürk Caddesi No: 12", "Atatürk Caddesi No: 12", "[ADDRESS_1]")]
    [InlineData("Адрес: улица Ленина, д. 5", "улица Ленина, д. 5", "[ADDRESS_1]")]
    public void A6_personal_data_in_five_languages_is_replaced_and_restored(string text, string secret, string placeholder)
    {
        var redacted = TextRedactor.Redact(text);

        Assert.DoesNotContain(secret, redacted.Text, StringComparison.Ordinal);
        Assert.Contains(placeholder, redacted.Text, StringComparison.Ordinal);
        Assert.Equal(text, redacted.Restore(redacted.Text));
    }

    [Fact]
    public void A6_the_guests_known_name_and_contact_data_are_replaced_in_any_case_and_inside_sentences()
    {
        var redacted = TextRedactor.Redact("AYŞE here — Ayşe Yılmaz from room 214, call +90 532 123 45 67 or ayse.yilmaz@example.com. yılmaz family", _guest);

        foreach (var secret in new[] { "AYŞE", "Ayşe", "Yılmaz", "yılmaz", "ayse.yilmaz@example.com", "+90 532 123 45 67" })
        {
            Assert.DoesNotContain(secret, redacted.Text, StringComparison.Ordinal);
        }

        Assert.Contains("room 214", redacted.Text, StringComparison.Ordinal);
        Assert.Equal("AYŞE here — Ayşe Yılmaz from room 214, call +90 532 123 45 67 or ayse.yilmaz@example.com. yılmaz family", redacted.Restore(redacted.Text));
    }

    [Theory]
    [InlineData("I am hungry, two club sandwiches for room 214 please")]
    [InlineData("Can I have breakfast at 8:30 for 2 people?")]
    [InlineData("Kahvaltı saat kaçta?")]
    [InlineData("Wie lautet das WLAN-Passwort?")]
    public void A6_everyday_words_room_numbers_times_and_quantities_stay(string text) =>
        Assert.Equal(text, TextRedactor.Redact(text, _guest).Text);
}
