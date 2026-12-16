using System;
using System.Globalization;

namespace Util
{
    public static class Util
    {
        public static double GetUnitValue(this string number)
        {
            if (string.IsNullOrEmpty(number))
                return 0d;

            // 숫자 부분과 단위 부분 분리
            string numericPart = "";
            string unitPart = "";

            for (int i = 0; i < number.Length; i++)
            {
                char c = number[i];
                if (char.IsDigit(c) || c == '.' || c == '-')
                {
                    numericPart += c;
                }
                else
                {
                    unitPart = number.Substring(i);
                    break;
                }
            }

            // 숫자 부분 파싱
            if (!double.TryParse(numericPart, out double value))
                return 0d;

            // 단위가 없으면 그대로 반환
            if (string.IsNullOrEmpty(unitPart))
                return value;

            // 단위 인덱스 계산
            int unitIndex = GetUnitIndex(unitPart);

            // 1000^unitIndex 곱하기
            return value * Math.Pow(1000, unitIndex);
        }

        public static string FormatWithUnits(this float number)
        {
            double dNumber = number;
            return FormatWithUnits(dNumber);
        }

        public static string FormatWithUnits(this int number)
        {
            double dNumber = number;
            return FormatWithUnits(dNumber);
        }

        public static string FormatWithUnits(this long number)
        {
            double dNumber = number;
            return FormatWithUnits(dNumber);
        }

        /// <summary>
        /// 단가·틱당 산출처럼 소수가 의미 있는 값. 1000 미만은 소수 둘째 자리까지(8.64), 이상은 <see cref="FormatWithUnits(double)"/>.
        /// </summary>
        public static string FormatDecimalWithUnits(this double number)
        {
            return number < 1000 ? number.ToString("0.##") : FormatWithUnits(number);
        }

        /// <summary>
        /// 큰 수를 a·b·c 단위(1.5a)로 줄여 보일지. 꺼져 있으면 쉼표 자리수(1,500)로 보인다.
        /// 기본은 쉼표 표기다. 단위 표기가 필요하면 시작할 때 true로 켠다.
        /// </summary>
        public static bool UseUnitSuffix { get; set; }

        /// <summary>재화·수량 표시. <see cref="UseUnitSuffix"/>에 따라 쉼표 자리수 또는 a·b·c 단위로 보인다.</summary>
        public static string FormatWithUnits(this double number)
        {
            return UseUnitSuffix ? FormatWithUnitSuffix(number) : FormatWithComma(number);
        }

        /// <summary>정수 쉼표 자리수(1,500). 소수는 반올림한다. 기기 언어와 상관없이 쉼표로 묶는다.</summary>
        public static string FormatWithComma(this double number)
        {
            return number.ToString("#,0", CultureInfo.InvariantCulture);
        }

        /// <summary>a·b·c 단위 표기. 1000 미만은 정수, 이상은 앞 세 자리 + 단위(1.5a, 25.6b).</summary>
        public static string FormatWithUnitSuffix(this double number)
        {
            if (number < 1000)
                return number.ToString("0");

            int unitIndex = 0;
            double value = number;

            while (value >= 1000)
            {
                value /= 1000;
                unitIndex++;
            }

            // 앞 세 자리를 만드는 형식 지정
            string formatted;
            if (value >= 100)
            {
                formatted = value.ToString("0");
            }
            else if (value >= 10)
            {
                formatted = value.ToString("0.#");
            }
            else
            {
                formatted = value.ToString("0.##");
            }

            return $"{formatted}{GetUnitLabel(unitIndex - 1)}";
        }

        // 0 -> a, 1 -> b, ..., 25 -> z, 26 -> aa, 27 -> ab, ...
        private static string GetUnitLabel(int index)
        {
            if (index < 0) return "";

            string label = "";
            index++; // 1-based index for calculation

            while (index > 0)
            {
                index--;
                label = (char)('a' + (index % 26)) + label;
                index /= 26;
            }

            return label;
        }

        private static int GetUnitIndex(string unitLabel)
        {
            if (string.IsNullOrEmpty(unitLabel))
                return 0;

            int index = 0;
            for (int i = 0; i < unitLabel.Length; i++)
            {
                char c = unitLabel[i];
                if (c >= 'a' && c <= 'z')
                {
                    index = index * 26 + (c - 'a' + 1);
                }
            }
            return index;
        }

        public static bool ProbabilitySimulate_Percent(this float percent)
        {
            return UnityEngine.Random.value * 100f < percent;
        }

        public static string FormatTime(this TimeSpan time)
        {
            if (time.TotalSeconds > long.MaxValue)
            {
                throw new Exception("Time is too long");
            }
            else
            {
                long.TryParse(time.TotalSeconds.ToString(), out long seconds);
                return seconds.FormatTime();
            }
        }

        public static string FormatTime(this int time)
        {
            return FormatTime((long)time);
        }

        public static string FormatTime(this long time)
        {
            if (time <= 0)
                return "0s";

            var day = time / 86400;
            var hour = time % 86400 / 3600;
            var minute = time % 3600 / 60;
            var second = time % 60;

            if (day > 0)
                return $"{day}d {(hour == 0 ? "" : $"{hour}h")}";
            if (hour > 0)
                return $"{hour}h {(minute == 0 ? "" : $"{minute}m")}";
            if (minute > 0)
                return $"{minute}m {(second == 0 ? "" : $"{second}s")}";

            return $"{second}s";
        }
    }
}
