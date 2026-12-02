Feature: Private purchase request drafts
  Specialists can keep incomplete work and explicitly submit it after finishing the technical details.

  @US-TB09 @E1 @E2
  Scenario: A specialist resumes an incomplete manual draft and submits it once
    Given an active specialist for the draft scenarios
    When the specialist saves a manual draft without the protein value
    Then the draft is private and can be resumed by its owner
    When the specialist completes and submits the manual draft twice
    Then both submissions return the same registered request

  @US-TB02 @E2
  Scenario: An incomplete edit to a recurring draft prevents submission
    Given an active specialist for the draft scenarios
    And the recurring worker has generated a draft
    When the specialist saves an occurrence without the protein value
    Then submission identifies the missing field and preserves the occurrence draft
