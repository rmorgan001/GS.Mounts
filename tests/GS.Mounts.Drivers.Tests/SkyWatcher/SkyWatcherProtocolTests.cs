/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com)

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published
    by the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */
using System.Text;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.SkyWatcher;
using Shouldly;

namespace GS.Mounts.Drivers.Tests.SkyWatcher;

public sealed class SkyWatcherProtocolTests
{
    private static string Text(byte[] bytes) => Encoding.ASCII.GetString(bytes);

    [Fact]
    public void A_command_is_a_colon_the_letter_the_axis_the_data_and_a_carriage_return()
    {
        Text(SkyWatcherProtocol.Command(Axis.Axis1, 'e')).ShouldBe(":e1\r");
        Text(SkyWatcherProtocol.Command(Axis.Axis2, 'G', "30")).ShouldBe(":G230\r");
        Text(SkyWatcherProtocol.Command(Axis.Axis1, 'X', "0002")).ShouldBe(":X10002\r");
    }

    [Fact]
    public void Data_that_is_not_upper_case_hex_is_refused()
    {
        Should.Throw<ArgumentException>(() => SkyWatcherProtocol.Command(Axis.Axis1, 'S', "1f0000"));
        Should.Throw<ArgumentOutOfRangeException>(() => SkyWatcherProtocol.Command(Axis.Axis1, '1'));
    }

    [Theory]
    [InlineData(31, "1F0000")]
    [InlineData(0, "000000")]
    [InlineData(0x830802, "020883")]
    [InlineData(0xFFFFFF, "FFFFFF")]
    public void A_number_is_three_hex_bytes_the_least_significant_first(long number, string hex)
    {
        SkyWatcherProtocol.Hex24(number).ShouldBe(hex);
        SkyWatcherProtocol.ParseHex24(hex).ShouldBe(number);
    }

    [Fact]
    public void A_negative_number_is_its_24_bit_form()
    {
        SkyWatcherProtocol.Hex24(-1).ShouldBe("FFFFFF");
        SkyWatcherProtocol.Hex24(-256).ShouldBe("00FFFF");
    }

    [Fact]
    public void Data_that_is_not_whole_hex_bytes_is_a_format_error()
    {
        Should.Throw<FormatException>(() => SkyWatcherProtocol.ParseHex24("123"));
        Should.Throw<FormatException>(() => SkyWatcherProtocol.ParseHex24(""));
        Should.Throw<FormatException>(() => SkyWatcherProtocol.ParseHex24("ZZ0000"));
    }

    [Fact]
    public void The_advanced_command_set_writes_its_numbers_most_significant_first()
    {
        SkyWatcherProtocol.ParseHex32("0001F400").ShouldBe(0x1F400);
        Should.Throw<FormatException>(() => SkyWatcherProtocol.ParseHex32("123456789"));
    }

    [Theory]
    [InlineData("!0", "Unknown command")]
    [InlineData("!2", "Motor not stopped")]
    [InlineData("!4", "Motor not energised")]
    [InlineData("!Z", "not known")]
    public void An_error_reply_says_what_it_means(string reply, string meaning) =>
        SkyWatcherProtocol.ErrorMeaning(reply).ShouldContain(meaning);

    [Theory]
    [InlineData('a', 6)]
    [InlineData('e', 6)]
    [InlineData('j', 6)]
    [InlineData('k', 6)]
    [InlineData('q', 6)]
    [InlineData('D', 6)]
    [InlineData('g', 2)]
    [InlineData('n', 2)]
    [InlineData('f', 3)]
    [InlineData('G', 0)]
    [InlineData('J', 0)]
    [InlineData('K', 0)]
    [InlineData('W', 0)]
    [InlineData('z', 0)]
    public void A_reply_has_the_length_its_command_gives_it(char command, int length) =>
        SkyWatcherProtocol.ReplyFor(command).DataLength.ShouldBe(length);

    [Theory]
    [InlineData('r')]
    [InlineData('X')]
    public void A_register_peek_and_the_advanced_command_answer_in_hex_of_any_length(char command)
    {
        SkyWatcherProtocol.ReplyFor(command).DataLength.ShouldBeNull();
        SkyWatcherProtocol.ReplyFor(command).AllowedCharacters.ShouldNotBeNull();
    }

    [Fact]
    public void The_bootloader_command_is_never_built() =>
        Should.Throw<NotSupportedException>(() => SkyWatcherProtocol.Command(Axis.Axis1, 'Q', "55AA"));

    [Fact]
    public void Every_reply_is_hex_only_and_marks_errors_with_an_exclamation_mark()
    {
        foreach (var command in "aefgjGJKWXqr")
        {
            var spec = SkyWatcherProtocol.ReplyFor(command);
            spec.AllowedCharacters.ShouldBe("0123456789ABCDEF");
            spec.ErrorPrefix.ShouldBe((byte)'!');
            spec.Terminator.ShouldBe(SkyWatcherProtocol.End);
        }
    }
}
