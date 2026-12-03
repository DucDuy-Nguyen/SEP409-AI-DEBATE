using System;
using System.Text.Json.Serialization;

namespace SystemService.BLL.DTOs.Competition.Management
{
    public class PatchCompetitionRequest
    {
        private string? _title;
        private string? _description;
        private int? _formatId;
        private int? _maxParticipants;
        private DateTime? _registrationStart;
        private DateTime? _registrationEnd;
        private DateTime? _startDate;
        private DateTime? _endDate;
        private bool? _isPublic;

        public string? Title
        {
            get => _title;
            set
            {
                _title = value;
                HasTitle = true;
            }
        }

        public string? Description
        {
            get => _description;
            set
            {
                _description = value;
                HasDescription = true;
            }
        }

        public int? FormatId
        {
            get => _formatId;
            set
            {
                _formatId = value;
                HasFormatId = true;
            }
        }

        public int? MaxParticipants
        {
            get => _maxParticipants;
            set
            {
                _maxParticipants = value;
                HasMaxParticipants = true;
            }
        }

        public DateTime? RegistrationStart
        {
            get => _registrationStart;
            set
            {
                _registrationStart = value;
                HasRegistrationStart = true;
            }
        }

        public DateTime? RegistrationEnd
        {
            get => _registrationEnd;
            set
            {
                _registrationEnd = value;
                HasRegistrationEnd = true;
            }
        }

        public DateTime? StartDate
        {
            get => _startDate;
            set
            {
                _startDate = value;
                HasStartDate = true;
            }
        }

        public DateTime? EndDate
        {
            get => _endDate;
            set
            {
                _endDate = value;
                HasEndDate = true;
            }
        }

        private int? _forfeitAfterMinutes;

        /// <summary>No-show rule in minutes after the scheduled time (1-120). Can change until the competition ends.</summary>
        public int? ForfeitAfterMinutes
        {
            get => _forfeitAfterMinutes;
            set
            {
                _forfeitAfterMinutes = value;
                HasForfeitAfterMinutes = true;
            }
        }

        [JsonIgnore]
        public bool HasForfeitAfterMinutes { get; private set; }

        private int? _matchPrepSeconds;

        /// <summary>Default preparation time of a match (60-900 s). Matches already started keep theirs.</summary>
        public int? MatchPrepSeconds
        {
            get => _matchPrepSeconds;
            set
            {
                _matchPrepSeconds = value;
                HasMatchPrepSeconds = true;
            }
        }

        [JsonIgnore]
        public bool HasMatchPrepSeconds { get; private set; }

        private int? _matchTurnSeconds;

        /// <summary>Default time of one speaker turn (60-600 s). Matches already started keep theirs.</summary>
        public int? MatchTurnSeconds
        {
            get => _matchTurnSeconds;
            set
            {
                _matchTurnSeconds = value;
                HasMatchTurnSeconds = true;
            }
        }

        [JsonIgnore]
        public bool HasMatchTurnSeconds { get; private set; }

        private int? _matchTurnPrepSeconds;

        /// <summary>Default preparation before each speaker turn (0-300 s). Matches already started keep theirs.</summary>
        public int? MatchTurnPrepSeconds
        {
            get => _matchTurnPrepSeconds;
            set
            {
                _matchTurnPrepSeconds = value;
                HasMatchTurnPrepSeconds = true;
            }
        }

        [JsonIgnore]
        public bool HasMatchTurnPrepSeconds { get; private set; }

        private bool? _allowSpectators;

        /// <summary>Let spectators watch the match rooms. Can change until the competition ends.</summary>
        public bool? AllowSpectators
        {
            get => _allowSpectators;
            set
            {
                _allowSpectators = value;
                HasAllowSpectators = true;
            }
        }

        [JsonIgnore]
        public bool HasAllowSpectators { get; private set; }

        public bool? IsPublic
        {
            get => _isPublic;
            set
            {
                _isPublic = value;
                HasIsPublic = true;
            }
        }

        [JsonIgnore]
        public bool HasTitle { get; private set; }

        [JsonIgnore]
        public bool HasDescription { get; private set; }

        [JsonIgnore]
        public bool HasFormatId { get; private set; }

        [JsonIgnore]
        public bool HasMaxParticipants { get; private set; }

        [JsonIgnore]
        public bool HasRegistrationStart { get; private set; }

        [JsonIgnore]
        public bool HasRegistrationEnd { get; private set; }

        [JsonIgnore]
        public bool HasStartDate { get; private set; }

        [JsonIgnore]
        public bool HasEndDate { get; private set; }

        [JsonIgnore]
        public bool HasIsPublic { get; private set; }

        [JsonIgnore]
        public bool HasAnyProperty => HasTitle || HasDescription || HasFormatId || HasMaxParticipants ||
                                      HasRegistrationStart || HasRegistrationEnd || HasStartDate ||
                                      HasEndDate || HasIsPublic || HasForfeitAfterMinutes || HasAllowSpectators ||
                                      HasMatchPrepSeconds || HasMatchTurnSeconds || HasMatchTurnPrepSeconds;
    }
}
