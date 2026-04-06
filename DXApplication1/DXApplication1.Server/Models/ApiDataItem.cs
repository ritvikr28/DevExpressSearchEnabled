using System;

namespace DXApplication1.Models
{
    // Matches the objects inside payload.learners[] returned by the SIMS learners-search endpoint.
    public class ApiDataItem
    {
        public Guid LearnerExternalId { get; set; }
        public string? PreferredForename { get; set; }
        public string? PreferredSurname { get; set; }
        public string? LegalForename { get; set; }
        public string? LegalSurname { get; set; }
        public string? PreferredName { get; set; }
        public string? LegalName { get; set; }
        public DateTime? DateOfBirth { get; set; }
        public string? Gender { get; set; }
        public string? OnRollState { get; set; }
        public bool EnglishAdditionalLanguage { get; set; }
        public string? AdmissionNumber { get; set; }
        public string? PersonalPronoun { get; set; }
        public string? ImagePath { get; set; }
        public string? EnrollmentStatus { get; set; }
        public DateTime? AdmissionDate { get; set; }
        public DateTime? LeavingDate { get; set; }
    }
}
