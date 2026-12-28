using HospitalityOS.BuildingBlocks.Text;

namespace HospitalityOS.BuildingBlocks.Tests.Text;

/// <summary>Task 5.9: the minimal RFC 4180 reader and writer.</summary>
public sealed class CsvTests
{
    [Fact]
    public void Parse_reads_quotes_doubled_quotes_line_breaks_in_fields_CRLF_and_a_byte_order_mark()
    {
        var rows = Csv.Parse("﻿number,features\r\n101,\"sea view; \"\"quiet\"\"\"\r\n102,\"two\nlines\"\r\n");
        Assert.Equal(3, rows.Count);
        Assert.Equal(["number", "features"], rows[0]);
        Assert.Equal(["101", "sea view; \"quiet\""], rows[1]);
        Assert.Equal(["102", "two\nlines"], rows[2]);
        Assert.Equal([["a", ""], ["b"]], Csv.Parse("a,\nb"));
        Assert.Throws<FormatException>(() => Csv.Parse("a,\"open"));
    }

    [Fact]
    public void Write_quotes_when_needed_round_trips_and_defuses_formulas()
    {
        var text = Csv.Write([["a", "b,c", "say \"hi\""], ["=SUM(A1)", "-12.50", null]]);
        Assert.Equal("a,\"b,c\",\"say \"\"hi\"\"\"\r\n'=SUM(A1),-12.50,\r\n", text);
        Assert.Equal([["a", "b,c", "say \"hi\""], ["'=SUM(A1)", "-12.50", ""]], Csv.Parse(text));
    }
}
