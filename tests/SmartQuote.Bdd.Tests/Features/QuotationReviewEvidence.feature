Feature: Evidence-led review of poultry quotations

  @US-TB06 @E1 @E2
  Scenario: Confirmation requires an explicit choice between contradictory prices
    Given a quotation with two supported conflicting price candidates
    When purchasing attempts confirmation before choosing
    Then the quote remains pending verification
    When purchasing chooses the candidate citing page two
    Then both candidates and the selection are preserved in the review

  @US-TB07 @E1 @E2
  Scenario: A correction only records evidence from the stored PDF version
    Given an uploaded PDF processed for a field correction
    When purchasing submits a fragment from a different document version
    Then the quotation version is unchanged
    When purchasing submits the same fragment from the stored document version
    Then the correction retains the verified PDF anchor
