Feature: Reading saved simulations for comparison and download

  @US-TB03 @E1 @US-TB08 @E1
  Scenario: A manager compares two saved weighting configurations and an analyst downloads the original
    Given a purchase request with two saved simulations using the same offers and different weights
    When the manager compares those saved simulations
    Then the comparison identifies the change in weights without other input differences
    When the analyst downloads the original comparison workbook
    Then the workbook is an Excel export for the original run
